using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Hermes.WebFrontend.Client.Model;
using Hermes.WebFrontend.Client.Services.User;

namespace Hermes.WebFrontend.Client.Services.Auth;

/// <summary>
/// Validates sliding idle timeout, JWT access <c>exp</c>, and refreshes tokens via the API.
/// </summary>
public sealed class AuthSessionService(AuthTokenStore tokens, IHttpClientFactory httpFactory, IConfiguration config, ILogger<AuthSessionService> logger)
{
    public const string ANONYMOUS_HTTP_CLIENT_NAME = "HermesApiAnonymous";

    private static readonly JsonSerializerOptions _jsonWeb = JsonSerializerOptions.Web;
    private static readonly TimeSpan _expirationClockSkew = TimeSpan.FromMinutes(2);
    private readonly SemaphoreSlim _gate = new(1, 1);

    private sealed record RefreshTokenRequestBody(string RefreshToken);

    private enum RefreshResult
    {
        /// <summary>New tokens were stored.</summary>
        Renewed,

        /// <summary>The API rejected the refresh token, so the session has ended.</summary>
        Rejected,

        /// <summary>The API could not be reached or did not return tokens. The session may still be valid.</summary>
        Unavailable
    }

    /// <summary>
    /// Ensures tokens reflect a valid session: applies idle timeout, renews expired access via refresh, updates activity when authenticated.
    /// </summary>
    /// <returns>
    /// <c>true</c> if the user has a usable access token afterward; <c>false</c> if they are signed out or the token could not
    /// be renewed for now. In the latter case, the tokens are kept, and the next call tries again.
    /// </returns>
    public async Task<bool> EnsureSessionAsync(CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await tokens.EnsureLoadedFromStorageAsync(cancellationToken).ConfigureAwait(false);

            bool hasAccess = !string.IsNullOrEmpty(tokens.AccessToken);
            bool hasRefresh = !string.IsNullOrWhiteSpace(tokens.RefreshToken);
            if (!hasAccess && !hasRefresh)
                return false;

            int idleDays = GetIdleTimeoutDays();
            DateTimeOffset? last = tokens.LastActivityUtc;
            if (last.HasValue && DateTimeOffset.UtcNow - last.Value > TimeSpan.FromDays(idleDays))
            {
                await tokens.ClearAsync(cancellationToken).ConfigureAwait(false);
                return false;
            }

            if (hasAccess && IsAccessTokenAlive(tokens.AccessToken))
            {
                await tokens.TouchActivityAsync(cancellationToken).ConfigureAwait(false);
                return true;
            }

            if (!hasRefresh)
            {
                await tokens.ClearAsync(cancellationToken).ConfigureAwait(false);
                return false;
            }

            // Only a rejected token ends the session. If the API cannot be reached, the user stays signed in.
            RefreshResult result = await RefreshAsync(tokens.RefreshToken!.Trim()).ConfigureAwait(false);
            if (result is RefreshResult.Rejected)
                await tokens.ClearAsync(cancellationToken).ConfigureAwait(false);

            return result is RefreshResult.Renewed;
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>Checks whether the access token is still valid considering a small clock-skew safety window.</summary>
    private static bool IsAccessTokenAlive(string? accessToken)
    {
        DateTimeOffset? exp = accessToken.TryGetExpiresAtUtc();
        if (!exp.HasValue)
            return false;
        return exp.Value > DateTimeOffset.UtcNow.Add(_expirationClockSkew);
    }

    /// <summary>Returns the configured idle-timeout days or the default value.</summary>
    private int GetIdleTimeoutDays()
    {
        string? configuredIdleDays = config["Session:IdleTimeoutDays"];
        if (int.TryParse(configuredIdleDays, NumberStyles.Integer, CultureInfo.InvariantCulture, out int parsedIdleDays) && parsedIdleDays > 0)
            return parsedIdleDays;
        return 7;
    }

    /// <summary>
    /// Exchanges the refresh token for new tokens and stores them. Cannot be canceled by the request that triggered it:
    /// the API may already have replaced the token, and using the old one again would look like theft and end the session.
    /// </summary>
    private async Task<RefreshResult> RefreshAsync(string refreshToken)
    {
        try
        {
            HttpClient client = httpFactory.CreateClient(ANONYMOUS_HTTP_CLIENT_NAME);
            using HttpResponseMessage response = await client
                .PostAsJsonAsync("api/v1/auth/refresh", new RefreshTokenRequestBody(refreshToken), _jsonWeb, CancellationToken.None)
                .ConfigureAwait(false);

            // The API only uses this status code for invalid refresh tokens.
            if (response.StatusCode == HttpStatusCode.Unauthorized)
                return RefreshResult.Rejected;

            // Throws for all other errors, e.g. 429 (too many requests from the same network) or 503 (API is restarting).
            response.EnsureSuccessStatusCode();

            LoginResponseDto? body = await response.Content.ReadFromJsonAsync<LoginResponseDto>(_jsonWeb, CancellationToken.None).ConfigureAwait(false);
            if (string.IsNullOrEmpty(body?.AccessToken) || string.IsNullOrEmpty(body.RefreshToken))
                throw new InvalidOperationException("The refresh response contains no tokens.");

            await tokens.PersistAsync(body.AccessToken, body.RefreshToken, CancellationToken.None).ConfigureAwait(false);
            return RefreshResult.Renewed;
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Failed to renew the session. Trying again with the next request.");
            return RefreshResult.Unavailable;
        }
    }
}

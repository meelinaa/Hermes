using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using Hermes.WebFrontend.Client.Model;
using Microsoft.Extensions.Options;

namespace Hermes.WebFrontend.Session;

/// <summary>
/// Signs visitors in and out and keeps their access token up to date. Only the website and the cookies contain the tokens,
/// so neither the app nor any other script can read them.
/// </summary>
internal sealed class SessionService(
    IHttpClientFactory clients,
    IOptions<SessionOptions> options,
    TimeProvider timeProvider,
    ILogger<SessionService> logger)
{
    public const string HTTP_CLIENT_NAME = "HermesApi";

    /// <summary>
    /// The access token is renewed a bit earlier, so it cannot expire on its way to the API.
    /// </summary>
    private static readonly TimeSpan _expiryMargin = TimeSpan.FromSeconds(30);

    // When a page loads, the app often sends several requests at once. They share one renewal, because the API limits how
    // often each address may renew its tokens.
    private readonly ConcurrentDictionary<string, Lazy<Task<Renewal>>> _renewals = new();

    private sealed record Renewal(SessionStatus Status, SessionTokens? Tokens = null);

    /// <summary>
    /// The visitor, whose address the API needs for its limits. It gets the same information with forwarded requests.
    /// </summary>
    private sealed record Visitor(string? Address, string Scheme)
    {
        public static Visitor From(HttpContext context) => new(context.Connection.RemoteIpAddress?.ToString(), context.Request.Scheme);
    }

    /// <summary>
    /// Returns the visitor's access token, and renews it first if it has expired.
    /// </summary>
    /// <param name="context">The request. Its response gets the new cookies.</param>
    /// <returns>The status, and the access token if the visitor is signed in.</returns>
    public async Task<(SessionStatus Status, string? AccessToken)> GetAccessTokenAsync(HttpContext context)
    {
        string? accessToken = SessionCookies.Get(context.Request).AccessToken;
        return AccessToken.TryRead(accessToken)?.IsValidAt(timeProvider.GetUtcNow() + _expiryMargin) == true
            ? (SessionStatus.SignedIn, accessToken)
            : await RenewAsync(context);
    }

    /// <summary>
    /// Renews the visitor's tokens. The session only ends if the API rejects the refresh token. With any other problem, the
    /// visitor stays signed in, and the next request tries again.
    /// </summary>
    /// <param name="context">The request. Its response gets the new cookies.</param>
    /// <returns>The status, and the new access token if the visitor is signed in.</returns>
    public async Task<(SessionStatus Status, string? AccessToken)> RenewAsync(HttpContext context)
    {
        if (SessionCookies.Get(context.Request).RefreshToken is not { } refreshToken)
            return (SessionStatus.SignedOut, null);

        Visitor visitor = Visitor.From(context);
        Lazy<Task<Renewal>> renewal = _renewals.GetOrAdd(
            refreshToken, token => new Lazy<Task<Renewal>>(() => RequestNewTokensAsync(token, visitor)));
        try
        {
            (SessionStatus status, SessionTokens? tokens) = await renewal.Value;
            if (tokens is not null)
                SetCookies(context, tokens);
            else if (status is SessionStatus.SignedOut)
                SessionCookies.Delete(context);

            return (status, tokens?.AccessToken);
        }
        finally
        {
            // Also after an unexpected error, which would otherwise be repeated forever.
            _renewals.TryRemove(KeyValuePair.Create(refreshToken, renewal));
        }
    }

    /// <summary>
    /// Asks the API to sign the visitor in, and stores the tokens if this is successful.
    /// </summary>
    /// <returns>
    /// The user, or the API's response if it rejected the sign-in. Successful responses contain the tokens, so they are
    /// never returned.
    /// </returns>
    /// <exception cref="JsonException">The response is successful but does not contain valid tokens.</exception>
    public async Task<(SessionUserDto? User, HttpResponseMessage? Rejection)> SignInAsync(
        HttpContext context, SignInRequest credentials, CancellationToken cancellationToken)
    {
        HttpResponseMessage response = await PostAsync("api/v1/auth/login", credentials, Visitor.From(context), null, cancellationToken);
        if (!response.IsSuccessStatusCode)
            return (null, response);

        using (response)
        {
            SessionTokens tokens = await ReadTokensAsync(response, cancellationToken);
            SetCookies(context, tokens);
            return (AccessToken.TryRead(tokens.AccessToken)?.GetUser(), null);
        }
    }

    /// <summary>
    /// Ends the visitor's session or all sessions of the user. Does not delete the cookies.
    /// </summary>
    /// <returns>Whether the API has ended the sessions, or the visitor was not signed in.</returns>
    public async Task<bool> TryEndSessionsAsync(HttpContext context, bool allSessions, CancellationToken cancellationToken)
    {
        (SessionStatus status, string? accessToken) = await GetAccessTokenAsync(context);
        if (status is not SessionStatus.SignedIn)
            return status is SessionStatus.SignedOut;

        // Without a refresh token, the API ends all sessions, so it must never be missing by accident. If it has just been
        // renewed, the API also accepts the old one.
        string? refreshToken = allSessions ? null : SessionCookies.Get(context.Request).RefreshToken;
        if (!allSessions && string.IsNullOrWhiteSpace(refreshToken))
            return true;

        try
        {
            using HttpResponseMessage response = await PostAsync(
                "api/v1/auth/logout", new { refreshToken }, Visitor.From(context), accessToken, cancellationToken);
            response.EnsureSuccessStatusCode();
            return true;
        }
        catch (Exception exception) when (exception is HttpRequestException or OperationCanceledException)
        {
            logger.LogWarning(exception, "The API could not end the sessions of a user.");
            return false;
        }
    }

    private async Task<Renewal> RequestNewTokensAsync(string refreshToken, Visitor visitor)
    {
        try
        {
            // Other requests may wait for the same result, so canceling one of them must not cancel the renewal.
            using HttpResponseMessage response = await PostAsync(
                "api/v1/auth/refresh", new { refreshToken }, visitor, null, CancellationToken.None);

            // The API only uses this code for invalid refresh tokens.
            return response.StatusCode == HttpStatusCode.Unauthorized
                ? new Renewal(SessionStatus.SignedOut)
                : new Renewal(SessionStatus.SignedIn, await ReadTokensAsync(response, CancellationToken.None));
        }
        catch (Exception exception) when (exception is HttpRequestException or OperationCanceledException or JsonException)
        {
            logger.LogWarning(exception, "A session could not be renewed. The next request will try again.");
            return new Renewal(SessionStatus.Unavailable);
        }
    }

    private void SetCookies(HttpContext context, SessionTokens tokens) =>
        SessionCookies.Set(context, tokens, TimeSpan.FromDays(options.Value.IdleTimeoutDays), timeProvider.GetUtcNow());

    /// <summary>
    /// Reads and checks the tokens, so a visitor never gets cookies that cannot work.
    /// </summary>
    private async Task<SessionTokens> ReadTokensAsync(HttpResponseMessage response, CancellationToken cancellationToken)
    {
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync<SessionTokens>(cancellationToken) is { RefreshToken.Length: > 0 } tokens
            && tokens.RefreshTokenExpiresAt > timeProvider.GetUtcNow()
            && AccessToken.TryRead(tokens.AccessToken)?.GetUser() is not null
                ? tokens
                : throw new JsonException("The API did not return valid tokens.");
    }

    private async Task<HttpResponseMessage> PostAsync(
        string path, object body, Visitor visitor, string? accessToken, CancellationToken cancellationToken)
    {
        using HttpRequestMessage request = new(HttpMethod.Post, path) { Content = JsonContent.Create(body) };
        request.Headers.Add("X-Forwarded-Proto", visitor.Scheme);
        if (visitor.Address is not null)
            request.Headers.Add("X-Forwarded-For", visitor.Address);
        if (accessToken is not null)
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);

        return await clients.CreateClient(HTTP_CLIENT_NAME).SendAsync(request, cancellationToken);
    }
}

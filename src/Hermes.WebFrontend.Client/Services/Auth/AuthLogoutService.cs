using System.Net.Http.Json;
using System.Text.Json;
using Hermes.WebFrontend.Client.Services.NewsService;
using Microsoft.AspNetCore.Components;
using Microsoft.JSInterop;

namespace Hermes.WebFrontend.Client.Services.Auth;

/// <summary>
/// Signs the user out on this device or on all devices, clears the stored tokens, and reloads the login page.
/// </summary>
public sealed class AuthLogoutService(HttpClient http, AuthTokenStore tokens, NewsSubscriptionApiClient newsListCache, IJSRuntime js, NavigationManager nav, ILogger<AuthLogoutService> logger)
{
    private const string LOGOUT_PATH = "api/v1/auth/logout";
    private static readonly JsonSerializerOptions _jsonWeb = JsonSerializerOptions.Web;

    /// <summary>Body of the logout request. Without a token, the API signs out all devices.</summary>
    private sealed record LogoutRequestBody(string? RefreshToken);

    /// <summary>
    /// Signs out on this device only; other devices stay signed in. Also works if the API cannot be reached.
    /// </summary>
    public async Task SignOutAndReloadAsync(CancellationToken cancellationToken = default)
    {
        await tokens.EnsureLoadedFromStorageAsync(cancellationToken).ConfigureAwait(false);

        // Never sent without a token, because that would sign out all devices.
        if (!string.IsNullOrWhiteSpace(tokens.RefreshToken))
            await TryRequestLogoutAsync(tokens.RefreshToken, cancellationToken).ConfigureAwait(false);

        await ClearAndReloadAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Signs out on all devices, including this one. If that fails, the user stays signed in here and can try again,
    /// instead of wrongly assuming that all sessions have ended.
    /// </summary>
    /// <returns><see langword="true"/> if all sessions have ended; <see langword="false"/> if the request failed.</returns>
    public async Task<bool> TrySignOutEverywhereAndReloadAsync(CancellationToken cancellationToken = default)
    {
        if (!await TryRequestLogoutAsync(refreshToken: null, cancellationToken).ConfigureAwait(false))
            return false;

        await ClearAndReloadAsync(cancellationToken).ConfigureAwait(false);
        return true;
    }

    private async Task<bool> TryRequestLogoutAsync(string? refreshToken, CancellationToken cancellationToken)
    {
        try
        {
            using HttpResponseMessage response = await http
                .PostAsJsonAsync(LOGOUT_PATH, new LogoutRequestBody(refreshToken), _jsonWeb, cancellationToken)
                .ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
                logger.LogWarning("The logout API returned status code {StatusCode}.", (int)response.StatusCode);
            return response.IsSuccessStatusCode;
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Failed to call the logout API.");
            return false;
        }
    }

    private async Task ClearAndReloadAsync(CancellationToken cancellationToken)
    {
        await tokens.ClearAsync(cancellationToken).ConfigureAwait(false);
        newsListCache.Invalidate();

        try
        {
            await js.InvokeVoidAsync("hermesAuth.signOutAndReload", "/login");
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "JS interop failed for hermesAuth.signOutAndReload. Falling back to NavigationManager.");
            nav.NavigateTo("/login", forceLoad: true);
        }
    }
}

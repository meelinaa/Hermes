using System.Globalization;
using Blazored.LocalStorage;

namespace Hermes.WebFrontend.Client.Services.Auth;

/// <summary>
/// Persists JWT access + refresh tokens in browser local storage for API calls.
/// </summary>
public sealed class AuthTokenStore(ILocalStorageService localStorage)
{
    private const string ACCESS_KEY = "hermes.auth.accessToken";
    private const string REFRESH_KEY = "hermes.auth.refreshToken";
    private const string LAST_ACTIVITY_KEY = "hermes.auth.lastActivityUtc";
    private bool _loaded;
    private Task? _loading;

    /// <summary>Gets the current in-memory JWT access token.</summary>
    public string? AccessToken { get; private set; }

    /// <summary>Gets the current in-memory JWT refresh token.</summary>
    public string? RefreshToken { get; private set; }

    /// <summary>Last user activity in the app (UTC), for sliding idle timeout.</summary>
    public DateTimeOffset? LastActivityUtc { get; private set; }

    /// <summary>
    /// Loads tokens and session metadata from browser storage once. Parallel callers wait for the same load. Otherwise,
    /// they would see no tokens yet, and reloading a page would send a signed-in user to the login page.
    /// </summary>
    public async Task EnsureLoadedFromStorageAsync(CancellationToken cancellationToken = default)
    {
        if (_loaded)
            return;

        if (_loading is null or { IsCompleted: true })
            _loading = LoadFromStorageAsync();

        await _loading.WaitAsync(cancellationToken).ConfigureAwait(false);
    }

    private async Task LoadFromStorageAsync()
    {
        try
        {
            string? accessToken = await localStorage.GetItemAsync<string>(ACCESS_KEY).ConfigureAwait(false);
            string? refreshToken = await localStorage.GetItemAsync<string>(REFRESH_KEY).ConfigureAwait(false);
            string? activityRaw = await localStorage.GetItemAsync<string>(LAST_ACTIVITY_KEY).ConfigureAwait(false);

            // A login may have finished in the meantime; its tokens are newer.
            if (_loaded)
                return;

            AccessToken = accessToken;
            RefreshToken = refreshToken;
            LastActivityUtc = ParseActivity(activityRaw);
            _loaded = true;
        }
        catch (Exception)
        {
            // Not loaded, so the next call tries again. Expected on the server, where JavaScript (localStorage) is not available.
        }
    }

    /// <summary>Updates and persists the last user-activity timestamp.</summary>
    public async Task TouchActivityAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        LastActivityUtc = DateTimeOffset.UtcNow;
        try
        {
            await localStorage.SetItemAsync(LAST_ACTIVITY_KEY, LastActivityUtc.Value.ToString("O", CultureInfo.InvariantCulture), cancellationToken)
                .ConfigureAwait(false);
        }
        catch (Exception)
        {
            // Gracefully ignore storage write failures during SSR.
        }
    }

    /// <summary>Event raised whenever the access token is persisted or cleared.</summary>
    public event Action<string?>? AuthenticationStateChanged;

    /// <summary>Persists access and refresh tokens and updates activity timestamp.</summary>
    public async Task PersistAsync(string accessToken, string refreshToken, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        AccessToken = accessToken;
        RefreshToken = refreshToken;
        _loaded = true;
        try
        {
            await localStorage.SetItemAsync(ACCESS_KEY, accessToken, cancellationToken).ConfigureAwait(false);
            await localStorage.SetItemAsync(REFRESH_KEY, refreshToken, cancellationToken).ConfigureAwait(false);
            await TouchActivityAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (Exception)
        {
            // Gracefully ignore storage write failures during SSR.
        }
        AuthenticationStateChanged?.Invoke(accessToken);
    }

    /// <summary>Clears all stored authentication and session values.</summary>
    public async Task ClearAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        AccessToken = null;
        RefreshToken = null;
        LastActivityUtc = null;
        _loaded = false;
        try
        {
            await localStorage.RemoveItemAsync(ACCESS_KEY, cancellationToken).ConfigureAwait(false);
            await localStorage.RemoveItemAsync(REFRESH_KEY, cancellationToken).ConfigureAwait(false);
            await localStorage.RemoveItemAsync(LAST_ACTIVITY_KEY, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception)
        {
            // Gracefully ignore storage remove failures during SSR.
        }
        AuthenticationStateChanged?.Invoke(null);
    }

    /// <summary>Parses a round-trip timestamp string into UTC activity value.</summary>
    private static DateTimeOffset? ParseActivity(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
            return null;
        return DateTimeOffset.TryParse(raw, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out DateTimeOffset dto)
            ? dto
            : null;
    }
}

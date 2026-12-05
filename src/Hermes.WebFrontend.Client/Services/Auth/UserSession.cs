namespace Hermes.WebFrontend.Client.Services.Auth;

/// <summary>
/// Signs the user in and out and knows who is signed in. The tokens are in cookies that no script can read. So the app asks
/// the website, which also adds the access token to API requests and renews it.
/// </summary>
public sealed class UserSession(IHttpClientFactory clients, TimeProvider timeProvider, ILogger<UserSession> logger)
{
    public const string HTTP_CLIENT_NAME = "HermesSession";

    /// <summary>The path of the endpoints of the session on the website.</summary>
    public const string PATH = "session";

    /// <summary>Renews the access token (below <see cref="PATH"/>).</summary>
    public const string RENEW = "renew";

    /// <summary>Signs out on all devices (below <see cref="PATH"/>).</summary>
    public const string ALL = "all";
    private static readonly TimeSpan _retryDelay = TimeSpan.FromSeconds(2);
    private Task<SessionUserDto?>? _user;

    /// <summary>
    /// Occurs if somebody signs in or the session ends, also in another tab. The argument is who was signed in before.
    /// </summary>
    public event Action<SessionUserDto?>? Changed;

    /// <summary>
    /// Returns who is signed in, or <see langword="null"/> if nobody is. The website is only asked once. If it cannot be
    /// reached, this waits and tries again. A wrong answer would be a problem, because Blazor remembers it. If only a later
    /// answer was correct, the app would change between the login page and the requested page until the browser stops it.
    /// </summary>
    /// <param name="cancellationToken">A token to stop waiting.</param>
    public async Task<SessionUserDto?> GetUserAsync(CancellationToken cancellationToken = default)
    {
        while (true)
        {
            Task<SessionUserDto?> loading = _user ??= LoadUserAsync();
            try
            {
                return await loading.WaitAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (Exception exception) when (exception.IsConnectionProblem(cancellationToken))
            {
                logger.LogWarning(exception, "The website did not say who is signed in. Trying again soon.");

                // Unless somebody has signed in or tried again meanwhile
                if (_user == loading)
                    _user = null;
            }

            await Task.Delay(_retryDelay, timeProvider, cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Asks the website again who is signed in. "hermes-session.js" calls this when the user returns to this tab, because
    /// all tabs share the session, and somebody may have signed in or out in another one.
    /// </summary>
    [JSInvokable]
    public async Task CheckAsync()
    {
        Task<SessionUserDto?>? known = _user;
        try
        {
            SessionUserDto? user = await LoadUserAsync().ConfigureAwait(false);

            // Unless somebody has signed in or out here meanwhile
            if (_user == known)
                SetUser(user);
        }
        catch (Exception exception) when (exception.IsConnectionProblem())
        {
            // This does not mean that the session has ended.
            logger.LogWarning(exception, "The website did not say who is signed in.");
        }
    }

    /// <summary>
    /// Signs the user in.
    /// </summary>
    /// <param name="request">The email address and the password.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>Whether it was successful, or the reason why not.</returns>
    public async Task<ApiResult> SignInAsync(LoginRequestDto request, CancellationToken cancellationToken = default)
    {
        try
        {
            using HttpResponseMessage response = await CreateClient()
                .PostAsJsonAsync(PATH, request, cancellationToken)
                .ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
            {
                (string message, string? problemType) = await ApiResponseReader.ReadErrorAsync(response, cancellationToken).ConfigureAwait(false);

                // The password is right, but two-factor sign-in also needs a code. Any other 401 means wrong credentials.
                if (response.StatusCode == HttpStatusCode.Unauthorized && problemType != HermesProblemTypeConstants.TWO_FACTOR_REQUIRED)
                    return ApiResult.Failure("E-Mail-Adresse oder Passwort ist falsch.", statusCode: (int)response.StatusCode);
                return ApiResult.Failure(message, problemType, (int)response.StatusCode);
            }

            SetUser(await response.Content.ReadFromJsonAsync<SessionUserDto>(cancellationToken).ConfigureAwait(false));
            return ApiResult.Success();
        }
        catch (Exception exception) when (exception.IsConnectionProblem(cancellationToken))
        {
            logger.LogWarning(exception, "Signing in failed.");
            return ApiResult.Failure(ConnectionProblem.MESSAGE);
        }
    }

    /// <summary>
    /// Gets a new access token after the API has rejected the current one. If the session has ended, the user is signed out.
    /// </summary>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>Whether there is a new access token.</returns>
    public async Task<bool> TryRenewAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            using HttpResponseMessage response = await CreateClient()
                .PostAsync($"{PATH}/{RENEW}", content: null, cancellationToken)
                .ConfigureAwait(false);
            if (response.StatusCode == HttpStatusCode.NoContent)
                SetUser(null);

            return response.StatusCode == HttpStatusCode.OK;
        }
        catch (Exception exception) when (exception.IsConnectionProblem(cancellationToken))
        {
            // This does not mean that the session has ended.
            logger.LogWarning(exception, "The session could not be renewed.");
            return false;
        }
    }

    /// <summary>
    /// Signs out on this device only; other devices stay signed in. This only fails if the website cannot be reached,
    /// because only the website can delete the cookies.
    /// </summary>
    /// <returns>Whether the user is signed out now.</returns>
    public Task<bool> TrySignOutAsync() => TryEndAsync(PATH);

    /// <summary>
    /// Signs out on all devices, including this one. If this fails, the user stays signed in and can try again, instead of
    /// wrongly assuming that all sessions have ended.
    /// </summary>
    /// <returns>Whether all sessions have ended.</returns>
    public Task<bool> TrySignOutEverywhereAsync() => TryEndAsync($"{PATH}/{ALL}");

    private async Task<SessionUserDto?> LoadUserAsync()
    {
        using HttpResponseMessage response = await CreateClient().GetAsync(PATH).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        return response.StatusCode == HttpStatusCode.NoContent
            ? null
            : await response.Content.ReadFromJsonAsync<SessionUserDto>().ConfigureAwait(false);
    }

    private async Task<bool> TryEndAsync(string path)
    {
        try
        {
            using HttpResponseMessage response = await CreateClient().DeleteAsync(path).ConfigureAwait(false);
            response.EnsureSuccessStatusCode();
            SetUser(null);
            return true;
        }
        catch (Exception exception) when (exception.IsConnectionProblem())
        {
            logger.LogWarning(exception, "Signing out failed.");
            return false;
        }
    }

    private void SetUser(SessionUserDto? user)
    {
        SessionUserDto? previous = _user is { IsCompletedSuccessfully: true } ? _user.Result : null;
        _user = Task.FromResult(user);

        // The same user may have a new name.
        if (user?.UserId != previous?.UserId)
            Changed?.Invoke(previous);
    }

    private HttpClient CreateClient() => clients.CreateClient(HTTP_CLIENT_NAME);
}

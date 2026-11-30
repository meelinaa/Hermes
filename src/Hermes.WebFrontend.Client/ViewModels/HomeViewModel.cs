using Hermes.WebFrontend.Client.ApiModels;
using Hermes.WebFrontend.Client.Model;
using Hermes.WebFrontend.Client.Services.Api;
using Hermes.WebFrontend.Client.Services.Auth;
using Hermes.WebFrontend.Client.Services.User;

namespace Hermes.WebFrontend.Client.ViewModels;

/// <summary>
/// ViewModel managing dashboard presentation state, personalized welcome greetings, and live profile change updates.
/// </summary>
public sealed class HomeViewModel(
    IUserApiClient userApi,
    UserSession session,
    UserProfileRefreshStore profileRefresh) : IDisposable
{
    private Func<Task>? _profileChangedHandler;

    /// <summary>Event raised whenever the welcome message or state changes.</summary>
    public event Action? StateChanged;

    /// <summary>Gets the greeting. It only contains a name if it is known.</summary>
    public string WelcomeLine { get; private set; } = "Willkommen.";

    /// <summary>
    /// Initializes profile change subscriptions and retrieves the personalized greeting.
    /// </summary>
    public async Task InitializeAsync(CancellationToken cancellationToken = default)
    {
        _profileChangedHandler = OnProfileChangedAsync;
        profileRefresh.Subscribe(_profileChangedHandler);
        await LoadWelcomeAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Greets the user with the name from the profile. If it cannot be loaded, the name from the session is used, which may
    /// be outdated.
    /// </summary>
    public async Task LoadWelcomeAsync(CancellationToken cancellationToken = default)
    {
        SessionUserDto? user = await session.GetUserAsync(cancellationToken).ConfigureAwait(false);
        string? name = user?.Name;
        if (user is not null)
        {
            ApiResult<UserScopeDto> result = await userApi.GetUserProfileAsync(user.UserId, cancellationToken).ConfigureAwait(false);
            if (result.IsSuccess && !string.IsNullOrWhiteSpace(result.Value?.Name))
                name = result.Value.Name;
        }

        WelcomeLine = string.IsNullOrWhiteSpace(name) ? "Willkommen." : $"Willkommen {name.Trim()}.";
        NotifyStateChanged();
    }

    private async Task OnProfileChangedAsync()
    {
        await LoadWelcomeAsync().ConfigureAwait(false);
    }

    private void NotifyStateChanged() => StateChanged?.Invoke();

    /// <summary>
    /// Unsubscribes from profile change events and frees resources.
    /// </summary>
    public void Dispose()
    {
        if (_profileChangedHandler is not null)
        {
            profileRefresh.Unsubscribe(_profileChangedHandler);
            _profileChangedHandler = null;
        }
    }
}

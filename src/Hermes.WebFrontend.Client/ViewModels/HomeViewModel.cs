using Hermes.WebFrontend.Client.ApiModels;
using Hermes.WebFrontend.Client.Model;
using Hermes.WebFrontend.Client.Services.Api;
using Hermes.WebFrontend.Client.Services.Auth;
using Hermes.WebFrontend.Client.Services.User;

namespace Hermes.WebFrontend.Client.ViewModels;

/// <summary>
/// ViewModel of the home page: the personalized greeting, live profile change updates, and a poster for each newsletter.
/// </summary>
public sealed class HomeViewModel(
    IUserApiClient userApi,
    NewsSubscriptionApiClient newsletters,
    UserSession session,
    UserProfileRefreshStore profileRefresh,
    TimeProvider timeProvider) : IDisposable
{
    /// <summary>
    /// More than every user can have (10). If the limit is ever raised, the page links to the full list.
    /// </summary>
    public const int PAGE_SIZE = 20;

    private Func<Task>? _profileChangedHandler;

    /// <summary>Event raised whenever the welcome message or state changes.</summary>
    public event Action? StateChanged;

    /// <summary>Gets the greeting. It only contains a name if it is known.</summary>
    public string WelcomeLine { get; private set; } = "Willkommen.";

    /// <summary>Gets the posters of the user's newsletters, in the order in which they were created.</summary>
    public IReadOnlyList<NewsletterPoster> Posters { get; private set; } = [];

    /// <summary>Gets whether the newsletters are being loaded.</summary>
    public bool PostersLoading { get; private set; } = true;

    /// <summary>Gets why the newsletters could not be loaded, or <see langword="null"/>.</summary>
    public string? PostersError { get; private set; }

    /// <summary>Gets whether the user has more newsletters than the page shows.</summary>
    public bool HasMoreNewsletters { get; private set; }

    /// <summary>
    /// Initializes profile change subscriptions and retrieves the personalized greeting and the newsletters.
    /// </summary>
    public async Task InitializeAsync(CancellationToken cancellationToken = default)
    {
        _profileChangedHandler = OnProfileChangedAsync;
        profileRefresh.Subscribe(_profileChangedHandler);
        await Task.WhenAll(LoadWelcomeAsync(cancellationToken), LoadNewslettersAsync(cancellationToken)).ConfigureAwait(false);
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

    /// <summary>
    /// Loads the newsletters and creates their posters. If this fails, <see cref="PostersError"/> says why.
    /// </summary>
    public async Task LoadNewslettersAsync(CancellationToken cancellationToken = default)
    {
        PostersLoading = true;
        PostersError = null;
        NotifyStateChanged();

        int? userId = (await session.GetUserAsync(cancellationToken).ConfigureAwait(false))?.UserId;
        ApiResult<NewsListPageDto> result = userId is null
            ? ApiResult<NewsListPageDto>.Failure("Bitte erneut anmelden.")
            : await newsletters.GetPageAsync(userId.Value, 1, PAGE_SIZE, sortDescending: false, search: null, category: null, cancellationToken)
                .ConfigureAwait(false);

        DateTimeOffset now = timeProvider.GetUtcNow();
        List<NewsSubscriptionDto> items = result.Value?.Items ?? [];
        Posters = items.Select((newsletter, index) => NewsletterPoster.Create(newsletter, index + 1, now, timeProvider.LocalTimeZone)).ToList();
        HasMoreNewsletters = result.Value?.HasNextPage ?? false;
        PostersError = result.IsSuccess ? null : result.ErrorMessage ?? "Die Newsletter konnten nicht geladen werden.";
        PostersLoading = false;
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

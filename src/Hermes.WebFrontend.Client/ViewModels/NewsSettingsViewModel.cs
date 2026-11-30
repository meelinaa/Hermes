using System.Globalization;
using Hermes.WebFrontend.Client.ApiModels;
using Hermes.WebFrontend.Client.ApiModels.Enums;
using Hermes.WebFrontend.Client.Enums;
using Hermes.WebFrontend.Client.Services.Api;
using Hermes.WebFrontend.Client.Services.Auth;
using Hermes.WebFrontend.Client.Services.Notifications;

namespace Hermes.WebFrontend.Client.ViewModels;

/// <summary>
/// ViewModel managing newsletter subscription list filtering, pagination, toggling, and deletion.
/// </summary>
public sealed class NewsSettingsViewModel(
    NewsSubscriptionApiClient newsletters,
    UserSession session,
    IToastNotificationService toastService)
{
    private int _latestRequest;

    /// <summary>Event raised whenever ViewModel state changes to trigger UI updates.</summary>
    public event Action? StateChanged;

    /// <summary>Gets the list of active subscription items for the current page.</summary>
    public List<NewsSubscriptionDto> Items { get; private set; } = [];

    /// <summary>Gets or sets whether subscriptions are currently being fetched.</summary>
    public bool Loading { get; set; } = true;

    /// <summary>Gets or sets error message when fetching fails.</summary>
    public string? LoadError { get; set; }

    /// <summary>Gets the newsletter that the user wants to delete, until they confirm or cancel this.</summary>
    public NewsSubscriptionDto? NewsletterToDelete { get; private set; }

    /// <summary>Gets why <see cref="NewsletterToDelete"/> could not be deleted.</summary>
    public string? DeleteError { get; private set; }

    /// <summary>Gets or sets the ID of the item currently being deleted.</summary>
    public int? DeletingId { get; set; }

    /// <summary>Gets or sets the ID of the item whose active status is currently being toggled.</summary>
    public int? TogglingId { get; set; }

    /// <summary>Gets or sets the current page number (1-based).</summary>
    public int CurrentPage { get; set; } = 1;

    /// <summary>Gets or sets the number of items per page.</summary>
    public int PageSize { get; set; } = 20;

    /// <summary>Gets or sets whether the filter bar is visible.</summary>
    public bool ShowFilters { get; set; }

    /// <summary>Gets or sets whether items are sorted descending by ID.</summary>
    public bool SortDescending { get; set; }

    /// <summary>Gets or sets the keyword search filter input.</summary>
    public string SearchInput { get; set; } = string.Empty;

    /// <summary>Gets or sets the category filter value.</summary>
    public NewsCategory? CategoryFilter { get; set; }

    /// <summary>Gets the total count of matching subscriptions across all pages.</summary>
    public int? TotalCount { get; private set; }

    /// <summary>Gets the total number of pages.</summary>
    public int? TotalPages { get; private set; }

    /// <summary>Gets whether another page of results exists.</summary>
    public bool HasNextPage { get; private set; }

    /// <summary>Gets whether any search text or category filters are active.</summary>
    public bool HasActiveFilters => !string.IsNullOrWhiteSpace(SearchInput) || CategoryFilter is not null;

    /// <summary>Gets the selected category value formatted for HTML select elements.</summary>
    public string CategorySelectValue => CategoryFilter is NewsCategory c ? ((int)c).ToString(CultureInfo.InvariantCulture) : string.Empty;

    /// <summary>Toggles the filter bar visibility.</summary>
    public void ToggleFilters()
    {
        ShowFilters = !ShowFilters;
        NotifyStateChanged();
    }

    /// <summary>
    /// Fetches the list of newsletter subscriptions from the API using current filters and pagination. The filters can be
    /// changed meanwhile, so an older answer may arrive after a newer one. Only the answer to the latest request counts.
    /// </summary>
    public async Task LoadListAsync(CancellationToken cancellationToken = default)
    {
        int request = ++_latestRequest;
        Loading = true;
        LoadError = null;
        NotifyStateChanged();

        int? userId = (await session.GetUserAsync(cancellationToken).ConfigureAwait(false))?.UserId;
        ApiResult<NewsListPageDto> result = userId is null
            ? ApiResult<NewsListPageDto>.Failure("Bitte erneut anmelden.")
            : await newsletters.GetPageAsync(
                userId.Value,
                CurrentPage,
                PageSize,
                SortDescending,
                SearchInput,
                CategoryFilter,
                cancellationToken).ConfigureAwait(false);
        if (request != _latestRequest)
            return;

        // The page does not exist anymore, e.g. after deleting its last newsletter. The list would look empty.
        int lastPage = Math.Max(1, result.Value?.TotalPages ?? CurrentPage);
        if (CurrentPage > lastPage)
        {
            CurrentPage = lastPage;
            await LoadListAsync(cancellationToken).ConfigureAwait(false);
            return;
        }

        LoadError = result.ErrorMessage;
        Items = result.Value?.Items ?? [];
        TotalCount = result.Value?.TotalCount;
        TotalPages = result.Value?.TotalPages;
        HasNextPage = result.Value?.HasNextPage ?? false;
        CurrentPage = result.Value?.Page ?? CurrentPage;
        Loading = false;
        NotifyStateChanged();
    }

    /// <summary>Updates the category filter and reloads from the first page.</summary>
    public Task SetCategoryFilterAsync(NewsCategory? category)
    {
        CategoryFilter = category;
        CurrentPage = 1;
        return LoadListAsync();
    }

    /// <summary>Updates the sort direction and reloads from the first page.</summary>
    public Task SetSortDescendingAsync(bool descending)
    {
        SortDescending = descending;
        CurrentPage = 1;
        return LoadListAsync();
    }

    /// <summary>Updates the page size and reloads from the first page.</summary>
    public Task SetPageSizeAsync(int size)
    {
        if (size is 10 or 20 or 50)
        {
            PageSize = size;
            CurrentPage = 1;
        }
        return LoadListAsync();
    }

    /// <summary>Applies text search and category filters and reloads from the first page.</summary>
    public Task ApplyFiltersAsync()
    {
        CurrentPage = 1;
        return LoadListAsync();
    }

    /// <summary>Navigates to the previous page of subscriptions.</summary>
    public async Task PrevPageAsync(CancellationToken cancellationToken = default)
    {
        if (CurrentPage <= 1)
            return;
        CurrentPage--;
        await LoadListAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Navigates to the next page of subscriptions.</summary>
    public async Task NextPageAsync(CancellationToken cancellationToken = default)
    {
        if (!HasNextPage)
            return;
        CurrentPage++;
        await LoadListAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Turns the mails of a newsletter on or off. The switch shows the new state right away. If this fails, e.g. because the
    /// email address is not verified yet, it returns to the previous state, and the list stays visible.
    /// </summary>
    public async Task ToggleEnabledAsync(NewsSubscriptionDto n, bool targetEnabled, CancellationToken cancellationToken = default)
    {
        if (n.IsEnabled == targetEnabled)
            return;

        int? userId = (await session.GetUserAsync(cancellationToken).ConfigureAwait(false))?.UserId;
        if (userId is null)
        {
            LoadError = "Bitte erneut anmelden.";
            NotifyStateChanged();
            return;
        }

        TogglingId = n.Id;
        n.IsEnabled = targetEnabled;
        NotifyStateChanged();

        try
        {
            ApiResult result = await newsletters.SetEnabledAsync(userId.Value, n.Id, targetEnabled, cancellationToken).ConfigureAwait(false);
            if (result.IsSuccess)
            {
                toastService.ShowInfo($"Abonnement #{n.Id} {(targetEnabled ? "aktiviert" : "deaktiviert")}.", "News-Abonnements");
            }
            else
            {
                n.IsEnabled = !targetEnabled;
                toastService.ShowError(result.ErrorMessage!, "News-Abonnements");
            }
        }
        finally
        {
            TogglingId = null;
            NotifyStateChanged();
        }
    }

    /// <summary>Asks whether the newsletter should really be deleted.</summary>
    public void AskBeforeDeleting(NewsSubscriptionDto newsletter)
    {
        NewsletterToDelete = newsletter;
        DeleteError = null;
        NotifyStateChanged();
    }

    /// <summary>Keeps the newsletter.</summary>
    public void CancelDeleting()
    {
        if (DeletingId.HasValue)
            return;

        NewsletterToDelete = null;
        NotifyStateChanged();
    }

    /// <summary>Deletes <see cref="NewsletterToDelete"/>. If this fails, the user can try again.</summary>
    public async Task DeleteAsync(CancellationToken cancellationToken = default)
    {
        int? userId = (await session.GetUserAsync(cancellationToken).ConfigureAwait(false))?.UserId;
        if (userId is null || NewsletterToDelete is null || DeletingId.HasValue)
            return;

        DeletingId = NewsletterToDelete.Id;
        DeleteError = null;
        NotifyStateChanged();

        try
        {
            ApiResult result = await newsletters.DeleteAsync(userId.Value, NewsletterToDelete.Id, cancellationToken).ConfigureAwait(false);
            DeleteError = result.ErrorMessage;
            if (result.IsSuccess)
            {
                toastService.ShowSuccess($"„{TitleFor(NewsletterToDelete)}“ wurde gelöscht.", "Newsletter");
                NewsletterToDelete = null;
                await LoadListAsync(cancellationToken).ConfigureAwait(false);
            }
        }
        finally
        {
            DeletingId = null;
            NotifyStateChanged();
        }
    }

    /// <summary>Generates display title for a subscription card.</summary>
    public static string TitleFor(NewsSubscriptionDto n) => TitleFor(n.Keywords);

    /// <summary>Generates the title of a newsletter with these keywords.</summary>
    public static string TitleFor(List<string>? keywords) =>
        keywords is { Count: > 0 } ? string.Join(", ", keywords) : "Ohne Schlagworte";

    /// <summary>Formats keywords list for display.</summary>
    public static string FormatKeywords(NewsSubscriptionDto n) =>
        n.Keywords is { Count: > 0 } ? string.Join(", ", n.Keywords) : "—";

    /// <summary>Formats categories list for display in German.</summary>
    public static string FormatCategories(NewsSubscriptionDto n) =>
        n.Category is { Count: > 0 }
            ? string.Join(", ", n.Category.OrderBy(c => c.ToString()).Select(c => NewsEnumGermanDisplayConstants.CategoryDe(c)))
            : "—";

    /// <summary>Formats languages list for display in German.</summary>
    public static string FormatLanguages(NewsSubscriptionDto n) =>
        n.Languages is { Count: > 0 }
            ? string.Join(", ", n.Languages.OrderBy(l => l.ToString()).Select(l => NewsEnumGermanDisplayConstants.LanguageDe(l)))
            : "—";

    /// <summary>Formats countries list for display in German.</summary>
    public static string FormatCountries(NewsSubscriptionDto n) =>
        n.Countries is { Count: > 0 }
            ? string.Join(", ", n.Countries.OrderBy(c => c.ToString()).Select(c => NewsEnumGermanDisplayConstants.CountryDe(c)))
            : "—";

    /// <summary>Formats weekdays list for display.</summary>
    public static string FormatWeekdays(NewsSubscriptionDto n) =>
        n.SendOnWeekdays is { Count: > 0 } w
            ? string.Join(", ", w.OrderBy(d => (int)d).Select(ShortWeekday))
            : "—";

    /// <summary>Returns localized short weekday name.</summary>
    public static string ShortWeekday(Weekdays d) => d switch
    {
        Weekdays.Monday => "Mo",
        Weekdays.Tuesday => "Di",
        Weekdays.Wednesday => "Mi",
        Weekdays.Thursday => "Do",
        Weekdays.Friday => "Fr",
        Weekdays.Saturday => "Sa",
        Weekdays.Sunday => "So",
        _ => d.ToString()
    };

    /// <summary>Formats times list for display.</summary>
    public static string FormatTimes(NewsSubscriptionDto n) =>
        n.SendAtTimes is { Count: > 0 } t
            ? string.Join(", ", t.OrderBy(x => x).Select(x => x.ToString("HH:mm", CultureInfo.InvariantCulture)))
            : "—";

    private void NotifyStateChanged() => StateChanged?.Invoke();
}

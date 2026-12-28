namespace Hermes.WebFrontend.Client.ViewModels;

/// <summary>
/// ViewModel of the live feed. It starts with the latest news. Users can search with filters, and save the search as a
/// newsletter.
/// </summary>
public sealed class LiveFeedViewModel(
    INewsFeedApiClient newsFeedApi,
    NewsSubscriptionApiClient newsletters,
    UserSession session,
    IToastNotificationService toastService)
{
    private static readonly Weekdays[] _allWeekdays = Enum.GetValues<Weekdays>().ToArray();

    /// <summary>The latest news are in the language of the app, because news in all languages would not help anybody.</summary>
    private static Language LatestNewsLanguage => AppLanguages.Current == AppLanguages.ENGLISH ? Language.English : Language.German;

    /// <summary>Event raised whenever state changes to trigger UI re-renders.</summary>
    public event Action? StateChanged;

    /// <summary>Gets or sets the keyword search terms query string.</summary>
    public string Keywords { get; set; } = string.Empty;

    /// <summary>Gets the chosen categories.</summary>
    public FilterSelection<NewsCategory> Categories { get; } = new(NewsLabels.Category, () => Texts.AllCategories);

    /// <summary>Gets the chosen languages.</summary>
    public FilterSelection<Language> Languages { get; } = new(NewsLabels.Language, () => Texts.AllLanguages);

    /// <summary>Gets the chosen countries.</summary>
    public FilterSelection<Country> Countries { get; } = new(NewsLabels.Country, () => Texts.AllCountries);

    /// <summary>Gets the list of articles retrieved for the current filter criteria.</summary>
    public IReadOnlyList<NewsArticleDto> Articles { get; private set; } = [];

    /// <summary>Gets whether the feed shows the latest news and not the results of a search.</summary>
    public bool ShowsLatestNews { get; private set; } = true;

    /// <summary>Gets whether articles are currently being fetched.</summary>
    public bool IsLoading { get; private set; }

    /// <summary>Gets the user-facing error message if article fetching failed.</summary>
    public string? ErrorMessage { get; private set; }

    /// <summary>Gets whether the save subscription modal dialog is currently visible.</summary>
    public bool ShowSaveModal { get; private set; }

    /// <summary>Gets whether a save subscription request is in progress.</summary>
    public bool IsSaving { get; private set; }

    /// <summary>Gets any validation error encountered during subscription save.</summary>
    public string? SaveError { get; private set; }

    /// <summary>Gets the active delivery weekday selection map for the subscription dialog.</summary>
    public Dictionary<Weekdays, bool> SubscriptionDays { get; } = _allWeekdays.ToDictionary(
        d => d,
        d => d is Weekdays.Monday or Weekdays.Tuesday or Weekdays.Wednesday or Weekdays.Thursday or Weekdays.Friday);

    /// <summary>Gets the delivery time slots list for the subscription dialog.</summary>
    public List<string> SubscriptionTimes { get; } = ["08:00"];

    /// <summary>Gets or sets whether email dispatch is active for the created subscription.</summary>
    public bool SubscriptionEnabled { get; set; } = true;

    /// <summary>
    /// Loads the latest news when the user opens the page. If the user comes back to a search, its results stay.
    /// </summary>
    /// <returns>A task representing the asynchronous load operation.</returns>
    public Task InitializeAsync() => ShowsLatestNews ? LoadAsync(isLatestNews: true) : Task.CompletedTask;

    /// <summary>
    /// Searches with the filters. Without any, it loads the latest news.
    /// </summary>
    /// <returns>A task representing the asynchronous load operation.</returns>
    public Task LoadArticlesAsync() => LoadAsync(isLatestNews: !HasFilters);

    /// <summary>
    /// Asks the API for articles. Does nothing while another search is running, because each one counts towards the daily
    /// limit, and an older result could replace a newer one.
    /// </summary>
    private async Task LoadAsync(bool isLatestNews)
    {
        if (IsLoading)
            return;

        ShowsLatestNews = isLatestNews;
        IsLoading = true;
        ErrorMessage = null;
        NotifyStateChanged();

        try
        {
            // The user may have typed something without searching for it, so the latest news ignore the filters.
            NewsPreviewRequestDto request = isLatestNews
                ? new NewsPreviewRequestDto { Languages = [LatestNewsLanguage] }
                : new NewsPreviewRequestDto
                {
                    Keywords = string.IsNullOrWhiteSpace(Keywords) ? null : Keywords.Trim(),
                    Categories = Categories.ToRequest(),
                    Languages = Languages.ToRequest(),
                    Countries = Countries.ToRequest()
                };

            ApiResult<IReadOnlyList<NewsArticleDto>> result = await newsFeedApi.GetPreviewArticlesAsync(request).ConfigureAwait(false);
            Articles = result.Value ?? Articles;
            ErrorMessage = result.ErrorMessage;
        }
        finally
        {
            IsLoading = false;
            NotifyStateChanged();
        }
    }

    /// <summary>
    /// Removes all filters and shows the latest news again.
    /// </summary>
    /// <returns>A task representing the asynchronous load operation.</returns>
    public Task ClearFiltersAsync()
    {
        Keywords = string.Empty;
        Categories.Items.Clear();
        Languages.Items.Clear();
        Countries.Items.Clear();
        return LoadArticlesAsync();
    }

    /// <summary>
    /// Opens the save subscription modal pre-filled with current filter parameters.
    /// </summary>
    public void OpenSaveModal()
    {
        SaveError = null;
        ShowSaveModal = true;
        NotifyStateChanged();
    }

    /// <summary>
    /// Closes the save subscription modal.
    /// </summary>
    public void CloseSaveModal()
    {
        ShowSaveModal = false;
        SaveError = null;
        NotifyStateChanged();
    }

    /// <summary>
    /// Toggles the inclusion of a weekday in the subscription dispatch schedule.
    /// </summary>
    public void ToggleSubscriptionDay(Weekdays day)
    {
        if (SubscriptionDays.TryGetValue(day, out bool current))
        {
            SubscriptionDays[day] = !current;
            NotifyStateChanged();
        }
    }

    /// <summary>
    /// Adds a new delivery time slot to the subscription schedule.
    /// </summary>
    public void AddSubscriptionTimeSlot()
    {
        SubscriptionTimes.Add("12:00");
        NotifyStateChanged();
    }

    /// <summary>
    /// Removes a delivery time slot at the specified list index.
    /// </summary>
    public void RemoveSubscriptionTimeSlot(int index)
    {
        if (index >= 0 && index < SubscriptionTimes.Count)
        {
            SubscriptionTimes.RemoveAt(index);
            NotifyStateChanged();
        }
    }

    /// <summary>
    /// Updates the time string (HH:mm) at the specified time slot index. It is empty if the user clears the field.
    /// </summary>
    public void SetSubscriptionTime(int index, string? value)
    {
        if (index >= 0 && index < SubscriptionTimes.Count)
        {
            SubscriptionTimes[index] = value ?? string.Empty;
            NotifyStateChanged();
        }
    }

    /// <summary>
    /// Persists the active live feed filter configuration as a permanent email subscription.
    /// </summary>
    public async Task SaveAsSubscriptionAsync()
    {
        (NewsletterInput? input, SaveError) = NewsletterInput.Check(Keywords, SubscriptionDays, SubscriptionTimes);
        int? userId = (await session.GetUserAsync().ConfigureAwait(false))?.UserId;
        if (input is not null && userId is null)
            SaveError = Texts.FeedSaveSignInAgain;

        if (input is null || userId is null)
        {
            NotifyStateChanged();
            return;
        }

        IsSaving = true;
        NotifyStateChanged();

        try
        {
            CreateNewsletterSubscriptionPayloadDto payload = new()
            {
                Keywords = input.Keywords,
                Category = Categories.ToRequest(),
                Languages = HasFilters ? Languages.ToRequest() : [LatestNewsLanguage],
                Countries = Countries.ToRequest(),
                SendOnWeekdays = input.Weekdays,
                SendAtTimes = input.Times,
                IsEnabled = SubscriptionEnabled
            };

            ApiResult<CreateNewsletterSubscriptionResponseDto> result =
                await newsletters.CreateAsync(userId.Value, payload).ConfigureAwait(false);
            SaveError = result.ErrorMessage;
            if (result.IsSuccess)
            {
                ShowSaveModal = false;
                toastService.ShowSuccess(Texts.FeedSaved, Texts.FeedSavedTitle);
            }
        }
        finally
        {
            IsSaving = false;
            NotifyStateChanged();
        }
    }

    private bool HasFilters =>
        !string.IsNullOrWhiteSpace(Keywords) || Categories.Items.Count + Languages.Items.Count + Countries.Items.Count > 0;

    private void NotifyStateChanged() => StateChanged?.Invoke();
}

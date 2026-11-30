using System.Globalization;
using System.Text.Json;
using Hermes.WebFrontend.Client.ApiModels;
using Hermes.WebFrontend.Client.ApiModels.Enums;
using Hermes.WebFrontend.Client.Enums;
using Hermes.WebFrontend.Client.Services.Api;
using Hermes.WebFrontend.Client.Services.Auth;
using Hermes.WebFrontend.Client.Services.Notifications;

namespace Hermes.WebFrontend.Client.ViewModels;

/// <summary>
/// ViewModel managing individual newsletter subscription creation, modification, validation, and multi-select filtering.
/// </summary>
public sealed class NewsSubscriptionCardViewModel(
    NewsSubscriptionApiClient newsletters,
    UserSession session,
    IToastNotificationService toastService)
{
    private static readonly Weekdays[] AllWeekdays = Enum.GetValues<Weekdays>().ToArray();

    private string? _savedInputs;

    /// <summary>Event raised whenever ViewModel state changes to trigger UI updates.</summary>
    public event Action? StateChanged;

    /// <summary>Gets the ID of the subscription being edited, or 0 if creating a new subscription.</summary>
    public int EditingId { get; private set; }

    /// <summary>Gets whether the form is in edit mode for an existing subscription.</summary>
    public bool IsEditing => EditingId > 0;

    /// <summary>Gets the localized header title text for the card.</summary>
    public string EditingLabel => IsEditing ? "News-Einstellungen bearbeiten" : "Neue News-Einstellung";

    /// <summary>Gets or sets raw comma-separated keywords input.</summary>
    public string KeywordsRaw { get; set; } = string.Empty;

    /// <summary>Gets the set of currently selected news categories.</summary>
    public HashSet<NewsCategory> SelectedCategories { get; } = [];

    /// <summary>Gets the set of currently selected news languages.</summary>
    public HashSet<Language> SelectedLanguages { get; } = [];

    /// <summary>Gets the set of currently selected countries.</summary>
    public HashSet<Country> SelectedCountries { get; } = [];

    /// <summary>Gets the active state map for all days of the week.</summary>
    public Dictionary<Weekdays, bool> DayActive { get; } = AllWeekdays.ToDictionary(d => d, _ => false);

    /// <summary>Gets the list of delivery time strings (HH:mm).</summary>
    public List<string> SharedTimes { get; } = ["10:00"];

    /// <summary>Gets or sets whether newsletter dispatch is active for this subscription.</summary>
    public bool IsEnabled { get; set; } = true;

    /// <summary>Gets whether the newsletter is still being loaded.</summary>
    public bool IsLoading { get; private set; }

    /// <summary>Gets why the newsletter could not be loaded.</summary>
    public string? LoadError { get; private set; }

    /// <summary>Gets whether a save request is in flight.</summary>
    public bool IsSaving { get; private set; }

    /// <summary>Gets why the newsletter could not be saved.</summary>
    public string? SaveError { get; private set; }

    /// <summary>Gets whether the user has changed something and not saved it yet.</summary>
    public bool HasChanges => _savedInputs is not null && _savedInputs != GetInputs();

    /// <summary>Gets summary text of selected categories for dropdown button.</summary>
    public string CategorySummaryText => SelectionSummary(SelectedCategories, NewsEnumGermanDisplayConstants.CategoryDe, "Noch keine Kategorie gewählt");

    /// <summary>Gets summary text of selected languages for dropdown button.</summary>
    public string LanguageSummaryText => SelectionSummary(SelectedLanguages, NewsEnumGermanDisplayConstants.LanguageDe, "Noch keine Sprache gewählt");

    /// <summary>Gets summary text of selected countries for dropdown button.</summary>
    public string CountrySummaryText => SelectionSummary(SelectedCountries, NewsEnumGermanDisplayConstants.CountryDe, "Noch kein Land gewählt");

    /// <summary>
    /// Loads a newsletter, so the form never shows an outdated one. Without an ID, the form is empty.
    /// </summary>
    public async Task LoadAsync(int? id, CancellationToken cancellationToken = default)
    {
        if (id is null)
        {
            ApplyInitialModel(null);
            return;
        }

        EditingId = id.Value;
        IsLoading = true;
        NotifyStateChanged();

        int? userId = (await session.GetUserAsync(cancellationToken).ConfigureAwait(false))?.UserId;
        ApiResult<NewsSubscriptionDto> result = userId is null
            ? ApiResult<NewsSubscriptionDto>.Failure("Bitte erneut anmelden.")
            : await newsletters.GetAsync(userId.Value, id.Value, cancellationToken).ConfigureAwait(false);

        IsLoading = false;
        LoadError = result.ErrorMessage;
        if (result.Value is null)
            NotifyStateChanged();
        else
            ApplyInitialModel(result.Value);
    }

    /// <summary>
    /// Populates the form fields from an existing subscription or resets to defaults for new creation.
    /// </summary>
    public void ApplyInitialModel(NewsSubscriptionDto? initialModel)
    {
        SaveError = null;
        if (initialModel is null)
        {
            EditingId = 0;
            ResetEmptyForm();
            return;
        }

        EditingId = initialModel.Id;
        IsEnabled = initialModel.IsEnabled;
        KeywordsRaw = initialModel.Keywords is { Count: > 0 } ? string.Join(", ", initialModel.Keywords) : string.Empty;

        SelectedCategories.Clear();
        if (initialModel.Category is not null)
        {
            foreach (NewsCategory c in initialModel.Category)
                SelectedCategories.Add(c);
        }

        SelectedLanguages.Clear();
        if (initialModel.Languages is not null)
        {
            foreach (Language l in initialModel.Languages)
                SelectedLanguages.Add(l);
        }

        SelectedCountries.Clear();
        if (initialModel.Countries is not null)
        {
            foreach (Country c in initialModel.Countries)
                SelectedCountries.Add(c);
        }

        foreach (Weekdays d in AllWeekdays)
            DayActive[d] = false;
        foreach (Weekdays d in initialModel.SendOnWeekdays ?? [])
            DayActive[d] = true;

        SharedTimes.Clear();
        if (initialModel.SendAtTimes is { Count: > 0 } at)
        {
            foreach (TimeOnly t in at.OrderBy(x => x))
                SharedTimes.Add(t.ToString("HH:mm", CultureInfo.InvariantCulture));
        }
        else
        {
            SharedTimes.Add("10:00");
        }

        _savedInputs = GetInputs();
        NotifyStateChanged();
    }

    /// <summary>
    /// Resets all form fields to default empty state.
    /// </summary>
    public void ResetEmptyForm()
    {
        KeywordsRaw = string.Empty;
        IsEnabled = true;
        SelectedCategories.Clear();
        SelectedLanguages.Clear();
        SelectedCountries.Clear();
        foreach (Weekdays d in AllWeekdays)
            DayActive[d] = false;
        SharedTimes.Clear();
        SharedTimes.Add("10:00");
        _savedInputs = GetInputs();
        NotifyStateChanged();
    }

    /// <summary>Toggles selection of a specific news category.</summary>
    public void ToggleCategory(NewsCategory category, bool on)
    {
        if (on) SelectedCategories.Add(category);
        else SelectedCategories.Remove(category);
        NotifyStateChanged();
    }

    /// <summary>Toggles selection of a specific language.</summary>
    public void ToggleLanguage(Language language, bool on)
    {
        if (on) SelectedLanguages.Add(language);
        else SelectedLanguages.Remove(language);
        NotifyStateChanged();
    }

    /// <summary>Toggles selection of a specific country.</summary>
    public void ToggleCountry(Country country, bool on)
    {
        if (on) SelectedCountries.Add(country);
        else SelectedCountries.Remove(country);
        NotifyStateChanged();
    }

    /// <summary>Toggles active state for a given weekday.</summary>
    public void ToggleDay(Weekdays day)
    {
        DayActive[day] = !DayActive[day];
        NotifyStateChanged();
    }

    /// <summary>
    /// Updates the time string for a specific slot index. It is empty if the user clears the field, so the form never uses
    /// a time that nobody can see.
    /// </summary>
    public void SetSharedTime(int index, string? value)
    {
        if (index < 0 || index >= SharedTimes.Count)
            return;
        SharedTimes[index] = value ?? string.Empty;
        NotifyStateChanged();
    }

    /// <summary>Adds a new delivery time slot.</summary>
    public void AddSharedTimeSlot()
    {
        SharedTimes.Add(SharedTimes.Count > 0 ? SharedTimes[^1] : "10:00");
        NotifyStateChanged();
    }

    /// <summary>Removes the delivery time slot at the specified index.</summary>
    public void RemoveSharedTimeSlot(int index)
    {
        if (SharedTimes.Count <= 1 || index < 0 || index >= SharedTimes.Count)
            return;
        SharedTimes.RemoveAt(index);
        NotifyStateChanged();
    }

    /// <summary>
    /// Checks the inputs and creates or changes the newsletter.
    /// </summary>
    /// <returns>Whether it was saved. If not, <see cref="SaveError"/> contains the reason.</returns>
    public async Task<bool> SaveAsync(CancellationToken cancellationToken = default)
    {
        if (IsSaving)
            return false;

        (NewsletterInput? input, SaveError) = NewsletterInput.Check(KeywordsRaw, DayActive, SharedTimes);
        IsSaving = input is not null;
        NotifyStateChanged();
        if (input is null)
            return false;

        try
        {
            int? userId = (await session.GetUserAsync(cancellationToken).ConfigureAwait(false))?.UserId;
            ApiResult result = userId is null
                ? ApiResult.Failure("Bitte erneut anmelden.")
                : await SaveAsync(userId.Value, input, cancellationToken).ConfigureAwait(false);

            SaveError = result.ErrorMessage;
            if (!result.IsSuccess)
                return false;

            _savedInputs = GetInputs();
            toastService.ShowSuccess($"„{NewsSettingsViewModel.TitleFor(input.Keywords)}“ wurde gespeichert.", "Newsletter");
            return true;
        }
        finally
        {
            IsSaving = false;
            NotifyStateChanged();
        }
    }

    private async Task<ApiResult> SaveAsync(int userId, NewsletterInput input, CancellationToken cancellationToken)
    {
        if (!IsEditing)
        {
            return await newsletters.CreateAsync(
                userId,
                new CreateNewsletterSubscriptionPayloadDto
                {
                    Keywords = input.Keywords,
                    Category = SelectedCategories.Count > 0 ? [.. SelectedCategories] : null,
                    Languages = SelectedLanguages.Count > 0 ? [.. SelectedLanguages] : null,
                    Countries = SelectedCountries.Count > 0 ? [.. SelectedCountries] : null,
                    SendOnWeekdays = input.Weekdays,
                    SendAtTimes = input.Times,
                    IsEnabled = IsEnabled
                },
                cancellationToken).ConfigureAwait(false);
        }

        return await newsletters.UpdateAsync(
            userId,
            new UpdateNewsletterSubscriptionPayloadDto
            {
                Id = EditingId,
                Keywords = input.Keywords,
                Category = SelectedCategories.Count > 0 ? [.. SelectedCategories] : null,
                Languages = SelectedLanguages.Count > 0 ? [.. SelectedLanguages] : null,
                Countries = SelectedCountries.Count > 0 ? [.. SelectedCountries] : null,
                SendOnWeekdays = input.Weekdays,
                SendAtTimes = input.Times,
                IsEnabled = IsEnabled
            },
            cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Returns all inputs as one text, so it is easy to see whether something has changed.</summary>
    private string GetInputs() => JsonSerializer.Serialize(new
    {
        Keywords = KeywordsRaw.Trim(),
        Categories = SelectedCategories.Order(),
        Languages = SelectedLanguages.Order(),
        Countries = SelectedCountries.Order(),
        Weekdays = DayActive.Where(day => day.Value).Select(day => day.Key).Order(),
        SharedTimes,
        IsEnabled
    });

    private static string SelectionSummary<T>(HashSet<T> selected, Func<T, string> labelDe, string emptyText)
    {
        if (selected.Count == 0)
            return emptyText;
        return string.Join(", ", selected.OrderBy(labelDe).Select(labelDe));
    }

    private void NotifyStateChanged() => StateChanged?.Invoke();
}

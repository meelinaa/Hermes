using Hermes.WebFrontend.Client.ApiModels;
using Hermes.WebFrontend.Client.Services.Api;
using Hermes.WebFrontend.Client.Services.TimeZones;

namespace Hermes.WebFrontend.Client.ViewModels;

/// <summary>
/// Changes the time zone in which the newsletters of the user arrive.
/// </summary>
public sealed class TimeZoneSettingsViewModel(IUserApiClient userApi, TimeProvider timeProvider)
{
    private int _userId;

    /// <summary>Gets the time zones to choose from.</summary>
    public IReadOnlyList<string> TimeZones { get; private set; } = [];

    /// <summary>Gets the time zone that the API uses now.</summary>
    public string SavedTimeZone { get; private set; } = string.Empty;

    /// <summary>Gets or sets the chosen time zone.</summary>
    public string SelectedTimeZone { get; set; } = string.Empty;

    /// <summary>Gets the time zone of the browser if it differs from the saved one, otherwise <see langword="null"/>.</summary>
    public string? OtherBrowserTimeZone { get; private set; }

    /// <summary>Gets whether the time zone is being saved.</summary>
    public bool IsSaving { get; private set; }

    /// <summary>Gets why saving failed, or <see langword="null"/>.</summary>
    public string? Error { get; private set; }

    /// <summary>Gets a message after saving, or <see langword="null"/>.</summary>
    public string? SavedMessage { get; private set; }

    /// <summary>Gets whether a new time zone can be saved.</summary>
    public bool CanSave => !IsSaving && SelectedTimeZone != SavedTimeZone && TimeZones.Contains(SelectedTimeZone);

    /// <summary>
    /// Shows the time zone of the user.
    /// </summary>
    /// <param name="userId">The user.</param>
    /// <param name="savedTimeZone">The time zone that the API uses now.</param>
    public void Initialize(int userId, string savedTimeZone)
    {
        _userId = userId;
        string? browserTimeZone = IanaTimeZones.GetId(timeProvider.LocalTimeZone);
        TimeZones = IanaTimeZones.GetAll(savedTimeZone, browserTimeZone);
        ShowSaved(savedTimeZone, browserTimeZone);
        Error = null;
        SavedMessage = null;
    }

    /// <summary>
    /// Chooses the time zone of the browser.
    /// </summary>
    public void UseBrowserTimeZone()
    {
        if (OtherBrowserTimeZone is not null)
            SelectedTimeZone = OtherBrowserTimeZone;
    }

    /// <summary>
    /// Saves the chosen time zone. The API plans the newsletters again.
    /// </summary>
    /// <param name="cancellationToken">A cancellation token.</param>
    public async Task SaveAsync(CancellationToken cancellationToken = default)
    {
        if (!CanSave)
            return;

        IsSaving = true;
        Error = null;
        SavedMessage = null;
        try
        {
            ApiResult<UserScopeDto> result = await userApi.ChangeTimeZoneAsync(_userId, SelectedTimeZone, cancellationToken).ConfigureAwait(false);
            if (!result.IsSuccess || result.Value is null)
            {
                Error = result.ErrorMessage ?? "Die Zeitzone konnte nicht gespeichert werden.";
                return;
            }

            ShowSaved(result.Value.TimeZone, IanaTimeZones.GetId(timeProvider.LocalTimeZone));
            SavedMessage = $"Gespeichert. Deine Newsletter kommen jetzt zu ihren Uhrzeiten in {SavedTimeZone}.";
        }
        finally
        {
            IsSaving = false;
        }
    }

    private void ShowSaved(string savedTimeZone, string? browserTimeZone)
    {
        SavedTimeZone = savedTimeZone;
        SelectedTimeZone = savedTimeZone;
        OtherBrowserTimeZone = browserTimeZone is not null && browserTimeZone != savedTimeZone ? browserTimeZone : null;
    }
}

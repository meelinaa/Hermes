namespace Hermes.WebFrontend.Client.ViewModels;

/// <summary>
/// Loads and saves the profile of the user: name, email address, and password. It lives as long as the app, so the page must
/// call <see cref="Close"/> when it is closed.
/// </summary>
public sealed class UserSettingsViewModel
{
    private readonly IUserApiClient _userApi;
    private readonly UserSession _session;
    private readonly UserProfileRefreshStore _profileRefresh;
    private readonly IToastNotificationService _toastService;
    private string _savedName = string.Empty;

    /// <summary>
    /// Initializes a new instance of the <see cref="UserSettingsViewModel"/> class.
    /// </summary>
    /// <param name="userApi">Loads and saves the profile.</param>
    /// <param name="session">Knows who is signed in.</param>
    /// <param name="profileRefresh">Tells the rest of the app that the profile has changed.</param>
    /// <param name="toastService">Shows that the profile has been saved.</param>
    /// <param name="verification">Verifies the email address.</param>
    public UserSettingsViewModel(
        IUserApiClient userApi,
        UserSession session,
        UserProfileRefreshStore profileRefresh,
        IToastNotificationService toastService,
        EmailVerificationViewModel verification)
    {
        _userApi = userApi;
        _session = session;
        _profileRefresh = profileRefresh;
        _toastService = toastService;
        Verification = verification;
        Verification.StateChanged += NotifyStateChanged;
        Verification.Verified += ShowProfile;
    }

    /// <summary>Occurs when the page must be rendered again.</summary>
    public event Action? StateChanged;

    /// <summary>Gets the dialog for verifying the email address.</summary>
    public EmailVerificationViewModel Verification { get; }

    /// <summary>Gets the numeric user ID.</summary>
    public int? ProfileUserId { get; private set; }

    /// <summary>Gets whether the profile has been loaded. Before this, nobody knows e.g. whether the address is verified.</summary>
    public bool IsLoaded { get; private set; }

    /// <summary>Gets why the profile could not be loaded.</summary>
    public string? LoadError { get; private set; }

    /// <summary>Gets whether the user has changed something and not saved it yet.</summary>
    public bool HasChanges =>
        IsLoaded && (ProfileName.Trim() != _savedName || ProfileEmail.Trim() != SavedEmail || IsAttemptingPasswordChange);

    /// <summary>Gets or sets the user's display name.</summary>
    public string ProfileName
    {
        get;
        set => SetInput(ref field, value);
    } = string.Empty;

    /// <summary>Gets or sets the user's email address.</summary>
    public string ProfileEmail
    {
        get;
        set => SetInput(ref field, value);
    } = string.Empty;

    /// <summary>Gets or sets whether the user's email address has been verified.</summary>
    public bool ProfileEmailVerified { get; set; }

    /// <summary>Gets the email address without unsaved changes. Codes are sent to this address.</summary>
    public string SavedEmail { get; private set; } = string.Empty;

    /// <summary>Gets or sets the current password, which is needed for a new email address or password.</summary>
    public string CurrentPassword
    {
        get;
        set
        {
            if (field == value)
                return;

            CurrentPasswordError = null;
            SetInput(ref field, value);
        }
    } = string.Empty;

    /// <summary>Gets or sets the error that is shown below the current password.</summary>
    public string? CurrentPasswordError { get; set; }

    /// <summary>Gets or sets the new password string.</summary>
    public string NewPassword
    {
        get;
        set => SetInput(ref field, value);
    } = string.Empty;

    /// <summary>Gets or sets whether profile saving is currently in flight.</summary>
    public bool ProfileBusy { get; set; }

    /// <summary>Gets why the profile could not be saved, unless the current password is the reason.</summary>
    public string? SaveError { get; private set; }

    /// <summary>Gets whether the user has entered characters in the new password field.</summary>
    public bool IsAttemptingPasswordChange => NewPassword.Length > 0;

    /// <summary>
    /// Gets whether the current password is needed. The API also checks this. It is not needed for different capital
    /// letters in the same email address.
    /// </summary>
    public bool NeedsCurrentPassword => IsAttemptingPasswordChange || HasNewEmail;

    private bool HasNewEmail => !string.Equals(ProfileEmail.Trim(), SavedEmail, StringComparison.OrdinalIgnoreCase);

    /// <summary>Gets whether the form passes all requirements to submit profile updates.</summary>
    public bool CanSaveProfile =>
        ProfileUserId is not null
        && !ProfileBusy
        && !string.IsNullOrWhiteSpace(ProfileName)
        && !string.IsNullOrWhiteSpace(ProfileEmail)
        && (!HasNewEmail || EmailRules.IsValid(ProfileEmail))
        && (!NeedsCurrentPassword || CurrentPassword.Length > 0)
        && (!IsAttemptingPasswordChange || PasswordRules.AreMet(NewPassword));

    /// <summary>Gets the time zone in which the newsletters arrive.</summary>
    public string ProfileTimeZone { get; private set; } = string.Empty;

    /// <summary>Gets whether submit button should visually appear inactive.</summary>
    public bool ProfileSubmitLooksInactive => !CanSaveProfile && !ProfileBusy;

    /// <summary>Gets the CSS class list for the profile save button.</summary>
    public string ProfileSubmitButtonClass =>
        "user-profile-submit" + (ProfileSubmitLooksInactive ? " user-profile-submit--inactive" : string.Empty);

    /// <summary>
    /// Loads the details of the user who is signed in.
    /// </summary>
    public async Task LoadAsync(CancellationToken cancellationToken = default)
    {
        IsLoaded = false;
        LoadError = null;
        NotifyStateChanged();

        ProfileUserId = (await _session.GetUserAsync(cancellationToken).ConfigureAwait(false))?.UserId;
        ApiResult<UserScopeDto> result = ProfileUserId is null
            ? ApiResult<UserScopeDto>.Failure(Texts.SignInAgain)
            : await _userApi.GetUserProfileAsync(ProfileUserId.Value, cancellationToken).ConfigureAwait(false);

        LoadError = result.ErrorMessage;
        if (result.Value is not null)
        {
            ShowProfile(result.Value);
            IsLoaded = true;
        }

        NotifyStateChanged();
    }

    /// <summary>
    /// Opens the dialog for verifying the saved email address.
    /// </summary>
    public Task OpenVerificationAsync(CancellationToken cancellationToken = default) =>
        ProfileUserId is { } userId ? Verification.OpenAsync(userId, SavedEmail, cancellationToken) : Task.CompletedTask;

    /// <summary>
    /// Saves the name, the email address, and the password. If something is wrong, an error message is shown.
    /// </summary>
    /// <returns>Whether the profile has been saved.</returns>
    public async Task<bool> UpdateProfileAsync(CancellationToken cancellationToken = default)
    {
        if (!CheckInputs() || ProfileUserId is not { } userId)
        {
            NotifyStateChanged();
            return false;
        }

        ProfileBusy = true;
        NotifyStateChanged();

        try
        {
            UserProfileUpdateRequestDto request = new()
            {
                Id = userId,
                Name = ProfileName.Trim(),
                Email = ProfileEmail.Trim(),
                NewPassword = NewPassword.Length == 0 ? null : NewPassword,
                CurrentPassword = CurrentPassword.Length == 0 ? null : CurrentPassword
            };

            ApiResult<UserScopeDto> result = await _userApi.UpdateUserAsync(request, cancellationToken).ConfigureAwait(false);
            if (!result.IsSuccess)
            {
                if (string.Equals(result.ProblemType, HermesProblemTypeConstants.WRONG_CURRENT_PASSWORD, StringComparison.Ordinal))
                    CurrentPasswordError = result.ErrorMessage;
                else
                    SaveError = result.ErrorMessage;

                return false;
            }

            CurrentPassword = string.Empty;
            NewPassword = string.Empty;
            _toastService.ShowSuccess(Texts.ProfileSaved, Texts.Profile);

            if (result.Value is not null)
                ShowProfile(result.Value);

            await _profileRefresh.NotifyAsync().ConfigureAwait(false);
            return true;
        }
        finally
        {
            ProfileBusy = false;
            NotifyStateChanged();
        }
    }

    /// <summary>
    /// Closes the dialog and forgets all passwords and changes when the page is closed. Otherwise, they would still be there
    /// when somebody opens it again.
    /// </summary>
    public void Close()
    {
        IsLoaded = false;
        SaveError = null;
        CurrentPasswordError = null;
        CurrentPassword = string.Empty;
        NewPassword = string.Empty;
        Verification.Close();
    }

    // Shows the first problem that it finds.
    private bool CheckInputs()
    {
        SaveError = null;
        CurrentPasswordError = null;

        if (ProfileUserId is null)
            SaveError = Texts.SignInAgain;
        else if (string.IsNullOrWhiteSpace(ProfileName) || string.IsNullOrWhiteSpace(ProfileEmail))
            SaveError = Texts.ProfileNameOrEmailMissing;
        else if (HasNewEmail && !EmailRules.IsValid(ProfileEmail))
            SaveError = Texts.EmailInvalid;
        else if (NeedsCurrentPassword && CurrentPassword.Length == 0)
            CurrentPasswordError = Texts.CurrentPasswordMissing;
        else if (IsAttemptingPasswordChange && !PasswordRules.AreMet(NewPassword))
            SaveError = Texts.NewPasswordInvalid.With(PasswordRules.Description);

        return SaveError is null && CurrentPasswordError is null;
    }

    // Updates the whole page, because the button for saving is not in the same component as the inputs.
    private void SetInput(ref string input, string value)
    {
        if (input == value)
            return;

        input = value;
        NotifyStateChanged();
    }

    private void ShowProfile(UserScopeDto user)
    {
        ProfileName = user.Name ?? ProfileName;
        ProfileEmail = user.Email ?? ProfileEmail;
        ProfileEmailVerified = user.IsEmailVerified;
        ProfileTimeZone = user.TimeZone;
        _savedName = ProfileName;
        SavedEmail = ProfileEmail;
    }

    private void NotifyStateChanged() => StateChanged?.Invoke();
}

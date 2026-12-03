using System.Globalization;
using Hermes.WebFrontend.Client.ApiModels;
using Hermes.WebFrontend.Client.Services.Api;
using Hermes.WebFrontend.Client.Services.Auth;
using Hermes.WebFrontend.Client.Services.Notifications;
using Hermes.WebFrontend.Client.Services.User;

namespace Hermes.WebFrontend.Client.ViewModels;

/// <summary>
/// ViewModel orchestrating user profile management, password updates, email verification modals, and account deletion workflows.
/// It lives as long as the app, so the page must call <see cref="Close"/> when it is closed.
/// </summary>
public sealed class UserSettingsViewModel(
    IUserApiClient userApi,
    UserSession session,
    UserProfileRefreshStore profileRefresh,
    IToastNotificationService toastService,
    TimeProvider timeProvider)
{
    private const string WRONG_OR_EXPIRED_CODE_MESSAGE = "Der Code ist falsch oder nicht mehr gültig. Prüfe ihn, oder fordere einen neuen an.";

    /// <summary>How long users have to wait for another code, like in the API.</summary>
    private static readonly TimeSpan _codeCooldown = TimeSpan.FromMinutes(1);

    /// <summary>For longer wait times, a message is easier to understand than a countdown.</summary>
    private static readonly TimeSpan _maxCountdown = TimeSpan.FromHours(1);

    private DateTimeOffset _nextCodeAt;
    private ITimer? _countdown;

    /// <summary>Notifies bound views when internal state or timers change.</summary>
    public event Action? StateChanged;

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

    private string _savedName = string.Empty;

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

    /// <summary>Gets or sets whether the email verification modal dialog is open.</summary>
    public bool ShowVerificationModal { get; set; }

    /// <summary>Gets or sets whether the account deletion confirmation modal dialog is open.</summary>
    public bool ShowDeleteAccountModal { get; set; }

    /// <summary>Gets or sets whether account deletion is currently executing.</summary>
    public bool DeleteAccountBusy { get; set; }

    /// <summary>Gets or sets the password that confirms that the account should be deleted.</summary>
    public string DeleteAccountPassword { get; set; } = string.Empty;

    /// <summary>Gets or sets account deletion error message.</summary>
    public string? DeleteAccountError { get; set; }

    /// <summary>Gets whether signing out on all devices is in progress.</summary>
    public bool SignOutEverywhereBusy { get; private set; }

    /// <summary>Gets the error message shown if signing out on all devices failed.</summary>
    public string? SignOutEverywhereError { get; private set; }

    /// <summary>Gets whether a verification code is being sent.</summary>
    public bool IsSendingCode { get; private set; }

    /// <summary>Gets or sets whether OTP code verification is in flight.</summary>
    public bool ConfirmCodeBusy { get; set; }

    /// <summary>Gets or sets the verification code typed by the user.</summary>
    public string VerificationCodeInput { get; set; } = string.Empty;

    /// <summary>Gets or sets verification code validation errors.</summary>
    public string? VerificationCodeError { get; set; }

    /// <summary>Gets or sets verification email dispatch errors.</summary>
    public string? VerificationSendError { get; set; }

    /// <summary>Gets how many seconds the user has to wait before they can request another code.</summary>
    public int SecondsUntilNextCode => Math.Max(0, (int)Math.Ceiling((_nextCodeAt - timeProvider.GetUtcNow()).TotalSeconds));

    /// <summary>
    /// Loads the details of the user who is signed in.
    /// </summary>
    public async Task LoadAsync(CancellationToken cancellationToken = default)
    {
        IsLoaded = false;
        LoadError = null;
        NotifyStateChanged();

        ProfileUserId = (await session.GetUserAsync(cancellationToken).ConfigureAwait(false))?.UserId;
        ApiResult<UserScopeDto> result = ProfileUserId is null
            ? ApiResult<UserScopeDto>.Failure("Bitte erneut anmelden.")
            : await userApi.GetUserProfileAsync(ProfileUserId.Value, cancellationToken).ConfigureAwait(false);

        LoadError = result.ErrorMessage;
        if (result.Value is not null)
        {
            ShowProfile(result.Value);
            IsLoaded = true;
        }

        NotifyStateChanged();
    }

    /// <summary>
    /// Updates the user profile name, email, and password via the API.
    /// </summary>
    public async Task<bool> UpdateProfileAsync(CancellationToken cancellationToken = default)
    {
        SaveError = null;
        CurrentPasswordError = null;

        if (ProfileUserId is null)
        {
            SaveError = "Bitte erneut anmelden.";
            NotifyStateChanged();
            return false;
        }

        if (string.IsNullOrWhiteSpace(ProfileName) || string.IsNullOrWhiteSpace(ProfileEmail))
        {
            SaveError = "Name und E-Mail dürfen nicht leer sein.";
            NotifyStateChanged();
            return false;
        }

        if (HasNewEmail && !EmailRules.IsValid(ProfileEmail))
        {
            SaveError = EmailRules.ERROR;
            NotifyStateChanged();
            return false;
        }

        string? newPw = NewPassword.Length == 0 ? null : NewPassword;
        string? curPw = CurrentPassword.Length == 0 ? null : CurrentPassword;
        if (NeedsCurrentPassword && curPw is null)
        {
            CurrentPasswordError = "Gib dein aktuelles Passwort ein, um deine E-Mail-Adresse oder dein Passwort zu ändern.";
            NotifyStateChanged();
            return false;
        }

        if (newPw is not null && !PasswordRules.AreMet(newPw))
        {
            SaveError = $"Das neue Passwort erfüllt nicht alle Anforderungen: {PasswordRules.DESCRIPTION}.";
            NotifyStateChanged();
            return false;
        }

        ProfileBusy = true;
        NotifyStateChanged();

        try
        {
            UserProfileUpdateRequestDto request = new()
            {
                Id = ProfileUserId.Value,
                Name = ProfileName.Trim(),
                Email = ProfileEmail.Trim(),
                NewPassword = newPw,
                CurrentPassword = curPw
            };

            ApiResult<UserScopeDto> result = await userApi.UpdateUserAsync(request, cancellationToken).ConfigureAwait(false);
            if (!result.IsSuccess)
            {
                if (string.Equals(result.ProblemType, HermesApiProblemTypeConstants.WRONG_CURRENT_PASSWORD, StringComparison.Ordinal))
                    CurrentPasswordError = result.ErrorMessage;
                else
                    SaveError = result.ErrorMessage;

                return false;
            }

            CurrentPassword = string.Empty;
            NewPassword = string.Empty;
            toastService.ShowSuccess("Profil erfolgreich gespeichert.", "Profil");

            if (result.Value is not null)
                ShowProfile(result.Value);

            await profileRefresh.NotifyAsync().ConfigureAwait(false);
            return true;
        }
        finally
        {
            ProfileBusy = false;
            NotifyStateChanged();
        }
    }

    /// <summary>
    /// Opens the dialog for verifying the address and sends a code, unless one has been sent within the last minute.
    /// </summary>
    public Task OpenEmailVerificationModalAsync(CancellationToken cancellationToken = default)
    {
        VerificationCodeInput = string.Empty;
        VerificationCodeError = null;
        VerificationSendError = null;
        ShowVerificationModal = true;
        StartCountdown();
        NotifyStateChanged();
        return SendVerificationCodeAsync(cancellationToken);
    }

    /// <summary>Closes the email verification dialog. Opening it again does not shorten the wait time.</summary>
    public void CloseEmailVerificationModal()
    {
        StopCountdown();
        ShowVerificationModal = false;
        VerificationCodeInput = string.Empty;
        NotifyStateChanged();
    }

    /// <summary>
    /// Sends a verification code. Does nothing while another one is being sent, or while the user has to wait.
    /// </summary>
    public async Task SendVerificationCodeAsync(CancellationToken cancellationToken = default)
    {
        if (ProfileUserId is null || IsSendingCode || SecondsUntilNextCode > 0)
            return;

        IsSendingCode = true;
        VerificationSendError = null;
        NotifyStateChanged();

        try
        {
            ApiResult result = await userApi.SendEmailVerificationCodeAsync(ProfileUserId.Value, cancellationToken).ConfigureAwait(false);
            TimeSpan? waitTime = result.IsSuccess ? _codeCooldown : result.RetryAfter;
            if (waitTime is not null)
                _nextCodeAt = timeProvider.GetUtcNow() + waitTime.Value;

            // Not an error, because a code has just been sent, e.g. after registering. So the user only sees the countdown.
            bool wasJustSent = result.ProblemType == HermesApiProblemTypeConstants.VERIFICATION_MAIL_LIMIT_REACHED && waitTime < _maxCountdown;
            VerificationSendError = wasJustSent ? null : result.ErrorMessage;
        }
        finally
        {
            IsSendingCode = false;
            StartCountdown();
            NotifyStateChanged();
        }
    }

    /// <summary>Returns the text of the button that sends another code.</summary>
    public string GetSendCodeText() => (IsSendingCode, SecondsUntilNextCode) switch
    {
        (true, _) => "Wird gesendet…",
        (_, int seconds) when seconds > 0 && seconds < _maxCountdown.TotalSeconds => $"Neuer Code in {FormatMmSs(seconds)}",
        _ => "Neuen Code senden"
    };

    /// <summary>Submits the entered verification OTP code to confirm email ownership.</summary>
    public async Task<bool> ConfirmVerificationCodeAsync(CancellationToken cancellationToken = default)
    {
        VerificationCodeError = null;
        string code = string.Concat(VerificationCodeInput.Where(character => !char.IsWhiteSpace(character)));
        if (ProfileUserId is null || code.Length == 0)
        {
            VerificationCodeError = ProfileUserId is null ? "Bitte erneut anmelden." : "Gib den Code aus der E-Mail ein.";
            NotifyStateChanged();
            return false;
        }

        ConfirmCodeBusy = true;
        NotifyStateChanged();

        try
        {
            ApiResult<UserScopeDto> result = await userApi.ConfirmEmailVerificationCodeAsync(ProfileUserId.Value, code, cancellationToken).ConfigureAwait(false);
            if (!result.IsSuccess)
            {
                VerificationCodeError = result.StatusCode is 400 or 404 or 422
                    ? WRONG_OR_EXPIRED_CODE_MESSAGE
                    : result.ErrorMessage;
                return false;
            }

            CloseEmailVerificationModal();
            toastService.ShowSuccess("E-Mail-Adresse wurde erfolgreich verifiziert.", "E-Mail");

            if (result.Value is not null)
                ShowProfile(result.Value);

            await profileRefresh.NotifyAsync().ConfigureAwait(false);
            return true;
        }
        finally
        {
            ConfirmCodeBusy = false;
            NotifyStateChanged();
        }
    }

    /// <summary>Opens the account deletion confirmation modal.</summary>
    public void OpenDeleteAccountModal()
    {
        DeleteAccountError = null;
        ShowDeleteAccountModal = true;
        NotifyStateChanged();
    }

    /// <summary>Closes the account deletion confirmation modal.</summary>
    public void CloseDeleteAccountModal()
    {
        if (DeleteAccountBusy)
            return;
        ShowDeleteAccountModal = false;
        DeleteAccountPassword = string.Empty;
        DeleteAccountError = null;
        NotifyStateChanged();
    }

    /// <summary>Permanently deletes the account and signs out. This needs the password.</summary>
    public async Task<bool> ConfirmDeleteAccountAsync(CancellationToken cancellationToken = default)
    {
        if (DeleteAccountBusy)
            return false;

        if (ProfileUserId is null || DeleteAccountPassword.Length == 0)
        {
            DeleteAccountError = ProfileUserId is null ? "Bitte erneut anmelden." : "Gib dein Passwort ein.";
            NotifyStateChanged();
            return false;
        }

        DeleteAccountError = null;
        DeleteAccountBusy = true;
        NotifyStateChanged();

        try
        {
            ApiResult result = await userApi.DeleteAccountAsync(ProfileUserId.Value, DeleteAccountPassword, cancellationToken).ConfigureAwait(false);
            if (!result.IsSuccess)
            {
                DeleteAccountError = result.ErrorMessage;
                return false;
            }

            ShowDeleteAccountModal = false;
            DeleteAccountPassword = string.Empty;
            await session.TrySignOutAsync().ConfigureAwait(false);
            return true;
        }
        finally
        {
            DeleteAccountBusy = false;
            NotifyStateChanged();
        }
    }

    /// <summary>Signs out on all devices. If this fails, an error message is shown.</summary>
    public async Task SignOutEverywhereAsync(CancellationToken cancellationToken = default)
    {
        if (SignOutEverywhereBusy)
            return;

        SignOutEverywhereError = null;
        SignOutEverywhereBusy = true;
        NotifyStateChanged();

        try
        {
            if (!await session.TrySignOutEverywhereAsync().ConfigureAwait(false))
                SignOutEverywhereError = "Das Abmelden hat nicht geklappt. Bitte versuche es noch einmal.";
        }
        finally
        {
            SignOutEverywhereBusy = false;
            NotifyStateChanged();
        }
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

    /// <summary>Formats remaining seconds into mm:ss display string.</summary>
    public static string FormatMmSs(int totalSeconds)
    {
        int m = totalSeconds / 60;
        int s = totalSeconds % 60;
        return string.Create(CultureInfo.InvariantCulture, $"{m}:{s:D2}");
    }

    // This only updates the display. The wait time does not depend on it, because browsers pause timers of pages in the
    // background, e.g. while the user opens the mail on a phone.
    private void StartCountdown()
    {
        if (!ShowVerificationModal || SecondsUntilNextCode == 0)
            return;

        _countdown ??= timeProvider.CreateTimer(
            _ =>
            {
                if (SecondsUntilNextCode == 0)
                    StopCountdown();
                NotifyStateChanged();
            },
            null,
            TimeSpan.FromSeconds(1),
            TimeSpan.FromSeconds(1));
    }

    private void StopCountdown()
    {
        _countdown?.Dispose();
        _countdown = null;
    }

    private void NotifyStateChanged() => StateChanged?.Invoke();

    /// <summary>
    /// Closes all dialogs and forgets all passwords and changes when the page is closed. Otherwise, they would still be
    /// there when somebody opens it again.
    /// </summary>
    public void Close()
    {
        IsLoaded = false;
        SaveError = null;
        CurrentPasswordError = null;
        StopCountdown();
        ShowVerificationModal = false;
        ShowDeleteAccountModal = false;
        DeleteAccountPassword = string.Empty;
        CurrentPassword = string.Empty;
        NewPassword = string.Empty;
    }
}

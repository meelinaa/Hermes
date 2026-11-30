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
    IToastNotificationService toastService)
{
    private const int RESEND_COOLDOWN_TOTAL_SECONDS = 180;
    private const string WRONG_OR_EXPIRED_CODE_MESSAGE =
        "Der eingegebene Code ist nicht richtig oder nicht mehr gültig. Bitte prüfen Sie den Code und versuchen Sie es erneut. " +
        "Wenn der Code abgelaufen ist oder weiterhin nicht funktioniert, können Sie nach Ablauf der Wartezeit unten eine neue Verifizierungs-E-Mail anfordern.";

    private Timer? _resendCooldownTimer;

    /// <summary>Notifies bound views when internal state or timers change.</summary>
    public event Action? StateChanged;

    /// <summary>Gets the numeric user ID.</summary>
    public int? ProfileUserId { get; private set; }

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

    private string _savedEmail = string.Empty;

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

    /// <summary>Gets or sets general profile operation feedback displayed to the user.</summary>
    public string? ProfileFeedback { get; set; }

    /// <summary>Gets whether the user has entered characters in the new password field.</summary>
    public bool IsAttemptingPasswordChange => NewPassword.Length > 0;

    /// <summary>
    /// Gets whether the current password is needed. The API also checks this. It is not needed for different capital
    /// letters in the same email address.
    /// </summary>
    public bool NeedsCurrentPassword =>
        IsAttemptingPasswordChange || !string.Equals(ProfileEmail.Trim(), _savedEmail, StringComparison.OrdinalIgnoreCase);

    /// <summary>Gets whether the form passes all requirements to submit profile updates.</summary>
    public bool CanSaveProfile =>
        ProfileUserId is not null
        && !ProfileBusy
        && !string.IsNullOrWhiteSpace(ProfileName)
        && !string.IsNullOrWhiteSpace(ProfileEmail)
        && (!NeedsCurrentPassword || CurrentPassword.Length > 0)
        && (!IsAttemptingPasswordChange || PasswordRules.AreMet(NewPassword));

    /// <summary>Gets whether submit button should visually appear inactive.</summary>
    public bool ProfileSubmitLooksInactive => !CanSaveProfile && !ProfileBusy;

    /// <summary>Gets the CSS class list for the profile save button.</summary>
    public string ProfileSubmitButtonClass =>
        "user-profile-submit" + (ProfileSubmitLooksInactive ? " user-profile-submit--inactive" : string.Empty);

    /// <summary>Gets the aria-disabled state for the profile submit button.</summary>
    public bool ProfileSubmitAriaDisabled => ProfileSubmitLooksInactive || ProfileBusy;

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

    /// <summary>Gets or sets whether the verification modal is opening and initial OTP dispatch is pending.</summary>
    public bool ModalOpenBusy { get; set; }

    /// <summary>Gets or sets whether a verification OTP resend is in flight.</summary>
    public bool ModalSendBusy { get; set; }

    /// <summary>Gets or sets whether OTP code verification is in flight.</summary>
    public bool ConfirmCodeBusy { get; set; }

    /// <summary>Gets or sets the verification code typed by the user.</summary>
    public string VerificationCodeInput { get; set; } = string.Empty;

    /// <summary>Gets or sets verification code validation errors.</summary>
    public string? VerificationCodeError { get; set; }

    /// <summary>Gets or sets verification email dispatch errors.</summary>
    public string? VerificationSendError { get; set; }

    /// <summary>Gets or sets the seconds remaining before resending verification email is permitted.</summary>
    public int ResendCooldownSecondsRemaining { get; set; }

    /// <summary>
    /// Loads the details of the user who is signed in.
    /// </summary>
    public async Task InitializeAsync(CancellationToken cancellationToken = default)
    {
        int? userId = (await session.GetUserAsync(cancellationToken).ConfigureAwait(false))?.UserId;
        if (userId is null)
        {
            ProfileFeedback = "Benutzer konnte nicht ermittelt werden. Bitte erneut anmelden.";
            NotifyStateChanged();
            return;
        }

        ProfileUserId = userId.Value;
        await LoadProfileAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Fetches profile information from the API and populates bound fields.
    /// </summary>
    public async Task LoadProfileAsync(CancellationToken cancellationToken = default)
    {
        if (ProfileUserId is null)
            return;

        ApiResult<UserScopeDto> result = await userApi.GetUserProfileAsync(ProfileUserId.Value, cancellationToken).ConfigureAwait(false);
        if (result.IsSuccess && result.Value is not null)
        {
            ShowProfile(result.Value);
        }
        else
        {
            ProfileFeedback = result.ErrorMessage;
        }

        NotifyStateChanged();
    }

    /// <summary>
    /// Updates the user profile name, email, and password via the API.
    /// </summary>
    public async Task<bool> UpdateProfileAsync(CancellationToken cancellationToken = default)
    {
        ProfileFeedback = null;
        CurrentPasswordError = null;

        if (ProfileUserId is null)
        {
            ProfileFeedback = "Benutzer konnte nicht ermittelt werden. Bitte erneut anmelden.";
            NotifyStateChanged();
            return false;
        }

        if (string.IsNullOrWhiteSpace(ProfileName) || string.IsNullOrWhiteSpace(ProfileEmail))
        {
            ProfileFeedback = "Name und E-Mail dürfen nicht leer sein.";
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
            ProfileFeedback = $"Das neue Passwort erfüllt nicht alle Anforderungen: {PasswordRules.DESCRIPTION}.";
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
                    ProfileFeedback = result.ErrorMessage;

                return false;
            }

            CurrentPassword = string.Empty;
            NewPassword = string.Empty;
            ProfileFeedback = "Profil gespeichert.";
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

    /// <summary>Opens the email verification dialog and sends an initial verification code.</summary>
    public async Task OpenEmailVerificationModalAsync(CancellationToken cancellationToken = default)
    {
        ProfileFeedback = null;
        VerificationCodeError = null;
        VerificationSendError = null;
        VerificationCodeInput = string.Empty;

        if (ProfileUserId is null)
        {
            ProfileFeedback = "Benutzer konnte nicht ermittelt werden. Bitte erneut anmelden.";
            NotifyStateChanged();
            return;
        }

        if (string.IsNullOrWhiteSpace(ProfileEmail))
        {
            ProfileFeedback = "Bitte zuerst eine E-Mail-Adresse eintragen.";
            NotifyStateChanged();
            return;
        }

        ModalOpenBusy = true;
        ShowVerificationModal = true;
        StopResendCooldownTimer();
        ResendCooldownSecondsRemaining = 0;
        NotifyStateChanged();

        try
        {
            bool ok = await SendVerificationEmailAsync(cancellationToken).ConfigureAwait(false);
            if (ok)
            {
                ResendCooldownSecondsRemaining = RESEND_COOLDOWN_TOTAL_SECONDS;
                ArmResendCooldownTimer();
            }
        }
        finally
        {
            ModalOpenBusy = false;
            NotifyStateChanged();
        }
    }

    /// <summary>Closes the email verification dialog and resets timer.</summary>
    public void CloseEmailVerificationModal()
    {
        StopResendCooldownTimer();
        ResendCooldownSecondsRemaining = 0;
        ShowVerificationModal = false;
        VerificationCodeInput = string.Empty;
        VerificationCodeError = null;
        VerificationSendError = null;
        NotifyStateChanged();
    }

    /// <summary>Resends a fresh verification OTP email when cooldown has expired.</summary>
    public async Task OnResendVerificationEmailAsync(CancellationToken cancellationToken = default)
    {
        if (ResendCooldownSecondsRemaining > 0 || ModalSendBusy || !ShowVerificationModal)
            return;

        VerificationSendError = null;
        VerificationCodeError = null;
        ModalSendBusy = true;
        NotifyStateChanged();

        try
        {
            bool ok = await SendVerificationEmailAsync(cancellationToken).ConfigureAwait(false);
            if (ok)
            {
                ResendCooldownSecondsRemaining = RESEND_COOLDOWN_TOTAL_SECONDS;
                ArmResendCooldownTimer();
            }
        }
        finally
        {
            ModalSendBusy = false;
            NotifyStateChanged();
        }
    }

    /// <summary>Dispatches OTP verification email request to the backend API.</summary>
    public async Task<bool> SendVerificationEmailAsync(CancellationToken cancellationToken = default)
    {
        if (ProfileUserId is null)
        {
            VerificationSendError = "Benutzer konnte nicht ermittelt werden.";
            NotifyStateChanged();
            return false;
        }

        ApiResult<SendVerificationMailResponseDto> result = await userApi.SendEmailVerificationCodeAsync(ProfileUserId.Value, cancellationToken).ConfigureAwait(false);
        if (!result.IsSuccess)
        {
            VerificationSendError = result.ErrorMessage;
            NotifyStateChanged();
            return false;
        }

        VerificationSendError = null;
        NotifyStateChanged();
        return true;
    }

    /// <summary>Submits the entered verification OTP code to confirm email ownership.</summary>
    public async Task<bool> ConfirmVerificationCodeAsync(CancellationToken cancellationToken = default)
    {
        VerificationCodeError = null;
        if (ProfileUserId is null)
        {
            VerificationCodeError = "Benutzer konnte nicht ermittelt werden.";
            NotifyStateChanged();
            return false;
        }

        string code = VerificationCodeInput.Trim();
        if (string.IsNullOrWhiteSpace(code))
        {
            VerificationCodeError = "Bitte den Code eingeben.";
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

            VerificationCodeError = null;
            StopResendCooldownTimer();
            ResendCooldownSecondsRemaining = 0;
            ShowVerificationModal = false;
            VerificationCodeInput = string.Empty;
            ProfileFeedback = "E-Mail-Adresse wurde verifiziert.";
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
            DeleteAccountError = ProfileUserId is null
                ? "Benutzer konnte nicht ermittelt werden. Bitte erneut anmelden."
                : "Gib dein Passwort ein.";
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
        _savedEmail = ProfileEmail;
    }

    /// <summary>Formats remaining seconds into mm:ss display string.</summary>
    public static string FormatMmSs(int totalSeconds)
    {
        int m = totalSeconds / 60;
        int s = totalSeconds % 60;
        return string.Create(CultureInfo.InvariantCulture, $"{m}:{s:D2}");
    }

    private void ArmResendCooldownTimer()
    {
        StopResendCooldownTimer();
        _resendCooldownTimer = new Timer(
            _ =>
            {
                if (!ShowVerificationModal)
                {
                    StopResendCooldownTimer();
                    return;
                }

                if (ResendCooldownSecondsRemaining > 0)
                    ResendCooldownSecondsRemaining--;

                if (ResendCooldownSecondsRemaining <= 0)
                    StopResendCooldownTimer();

                NotifyStateChanged();
            },
            null,
            TimeSpan.FromSeconds(1),
            TimeSpan.FromSeconds(1));
    }

    private void StopResendCooldownTimer()
    {
        _resendCooldownTimer?.Dispose();
        _resendCooldownTimer = null;
    }

    private void NotifyStateChanged() => StateChanged?.Invoke();

    /// <summary>
    /// Closes all dialogs and forgets all passwords when the page is closed. Otherwise, they would still be there when
    /// somebody opens it again.
    /// </summary>
    public void Close()
    {
        StopResendCooldownTimer();
        ShowVerificationModal = false;
        ShowDeleteAccountModal = false;
        DeleteAccountPassword = string.Empty;
        CurrentPassword = string.Empty;
        NewPassword = string.Empty;
    }
}

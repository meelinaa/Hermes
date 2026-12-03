using System.Text;
using Hermes.WebFrontend.Client.ApiModels;
using Hermes.WebFrontend.Client.Services.Api;
using Net.Codecrete.QrCodeGenerator;

namespace Hermes.WebFrontend.Client.ViewModels;

/// <summary>
/// Turns two-factor sign-in with an authenticator app on and off, and creates new recovery codes.
/// </summary>
public sealed class AuthenticatorSettingsViewModel(IAuthenticatorApiClient api)
{
    private int _userId;

    /// <summary>What the section shows.</summary>
    public enum Step
    {
        /// <summary>Whether it is on, with the buttons to change it.</summary>
        Overview,

        /// <summary>The password, which starts the setup.</summary>
        Password,

        /// <summary>The QR code and the secret, and the field for the first code.</summary>
        Setup,

        /// <summary>The new recovery codes, which are only shown once.</summary>
        RecoveryCodes,

        /// <summary>The password and a code, which turn it off.</summary>
        Disable,

        /// <summary>The password and a code, which create new recovery codes.</summary>
        ReplaceRecoveryCodes,
    }

    /// <summary>Gets what the section shows.</summary>
    public Step CurrentStep { get; private set; } = Step.Overview;

    /// <summary>Gets whether the status has been loaded.</summary>
    public bool IsLoaded { get; private set; }

    /// <summary>Gets why loading failed, or <see langword="null"/>.</summary>
    public string? LoadError { get; private set; }

    /// <summary>Gets whether signing in needs a code.</summary>
    public bool IsEnabled { get; private set; }

    /// <summary>Gets how many recovery codes have not been used.</summary>
    public int RecoveryCodesLeft { get; private set; }

    /// <summary>Gets or sets the entered password.</summary>
    public string Password { get; set; } = string.Empty;

    /// <summary>Gets or sets the entered code.</summary>
    public string Code { get; set; } = string.Empty;

    /// <summary>Gets the secret in groups of four characters, for typing it into the app.</summary>
    public string? Secret { get; private set; }

    /// <summary>Gets the address that the QR code contains. On a phone, it opens the app.</summary>
    public string? SetupUri { get; private set; }

    /// <summary>Gets the QR code as an image address (SVG).</summary>
    public string? QrCodeImage { get; private set; }

    /// <summary>Gets the new recovery codes, while they are shown.</summary>
    public IReadOnlyList<string> RecoveryCodes { get; private set; } = [];

    /// <summary>Gets whether a request is running.</summary>
    public bool IsBusy { get; private set; }

    /// <summary>Gets why the last step failed, or <see langword="null"/>.</summary>
    public string? Error { get; private set; }

    /// <summary>Gets a message after a change, or <see langword="null"/>.</summary>
    public string? Message { get; private set; }

    /// <summary>
    /// Loads whether two-factor sign-in is on.
    /// </summary>
    /// <param name="userId">The user.</param>
    /// <param name="cancellationToken">A token to cancel the request.</param>
    public async Task LoadAsync(int userId, CancellationToken cancellationToken = default)
    {
        _userId = userId;
        LoadError = null;
        ApiResult<AuthenticatorStatusDto> result = await api.GetStatusAsync(userId, cancellationToken).ConfigureAwait(false);
        if (!result.IsSuccess || result.Value is null)
        {
            LoadError = result.ErrorMessage ?? "Die Zwei-Faktor-Anmeldung konnte nicht geladen werden.";
            return;
        }

        ShowStatus(result.Value.IsEnabled, result.Value.RecoveryCodesLeft);
        IsLoaded = true;
    }

    /// <summary>Asks for the password to start the setup.</summary>
    public void BeginSetup() => GoTo(Step.Password);

    /// <summary>Asks for the password and a code to turn it off.</summary>
    public void BeginDisable() => GoTo(Step.Disable);

    /// <summary>Asks for the password and a code to create new recovery codes.</summary>
    public void BeginReplaceRecoveryCodes() => GoTo(Step.ReplaceRecoveryCodes);

    /// <summary>Goes back to the overview without changing anything.</summary>
    public void Cancel()
    {
        GoTo(Step.Overview);
        Secret = null;
        SetupUri = null;
        QrCodeImage = null;
    }

    /// <summary>
    /// Sends the current step: starts the setup, turns it on, turns it off, or creates new recovery codes.
    /// </summary>
    /// <param name="cancellationToken">A token to cancel the request.</param>
    public async Task SubmitAsync(CancellationToken cancellationToken = default)
    {
        if (IsBusy)
            return;

        Error = Validate();
        if (Error is not null)
            return;

        IsBusy = true;
        try
        {
            switch (CurrentStep)
            {
                case Step.Password:
                    await StartSetupAsync(cancellationToken).ConfigureAwait(false);
                    break;
                case Step.Setup:
                    ShowRecoveryCodes(await api.EnableAsync(_userId, Code.Trim(), cancellationToken).ConfigureAwait(false), enabled: true);
                    break;
                case Step.Disable:
                    ApiResult disabled = await api.DisableAsync(_userId, Password, Code.Trim(), cancellationToken).ConfigureAwait(false);
                    if (Fail(disabled))
                        return;
                    ShowStatus(isEnabled: false, recoveryCodesLeft: 0);
                    GoTo(Step.Overview);
                    Message = "Die Zwei-Faktor-Anmeldung ist ausgeschaltet. Zum Anmelden reicht jetzt dein Passwort.";
                    break;
                case Step.ReplaceRecoveryCodes:
                    ShowRecoveryCodes(
                        await api.ReplaceRecoveryCodesAsync(_userId, Password, Code.Trim(), cancellationToken).ConfigureAwait(false), enabled: false);
                    break;
            }
        }
        finally
        {
            IsBusy = false;
        }
    }

    /// <summary>
    /// Hides the recovery codes after the user has saved them.
    /// </summary>
    public void ConfirmRecoveryCodesSaved()
    {
        RecoveryCodes = [];
        GoTo(Step.Overview);
    }

    private async Task StartSetupAsync(CancellationToken cancellationToken)
    {
        ApiResult<AuthenticatorSetupDto> setup = await api.StartSetupAsync(_userId, Password, cancellationToken).ConfigureAwait(false);
        if (Fail(setup) || setup.Value is null)
            return;

        Secret = string.Join(" ", setup.Value.Secret.Chunk(4).Select(part => new string(part)));
        SetupUri = setup.Value.Uri;
        string svg = QrCode.EncodeText(setup.Value.Uri, QrCode.Ecc.Medium).ToSvgString(4);
        QrCodeImage = "data:image/svg+xml;base64," + Convert.ToBase64String(Encoding.UTF8.GetBytes(svg));
        GoTo(Step.Setup);
    }

    private void ShowRecoveryCodes(ApiResult<RecoveryCodesDto> result, bool enabled)
    {
        if (Fail(result) || result.Value is null)
            return;

        RecoveryCodes = result.Value.RecoveryCodes;
        ShowStatus(isEnabled: true, recoveryCodesLeft: RecoveryCodes.Count);
        Secret = null;
        SetupUri = null;
        QrCodeImage = null;
        GoTo(Step.RecoveryCodes);
        Message = enabled
            ? "Die Zwei-Faktor-Anmeldung ist eingeschaltet. Ab jetzt brauchst du beim Anmelden einen Code aus deiner App."
            : "Deine alten Wiederherstellungscodes gelten nicht mehr.";
    }

    private string? Validate() => CurrentStep switch
    {
        Step.Password when string.IsNullOrEmpty(Password) => "Bitte gib dein Passwort ein.",
        Step.Setup when string.IsNullOrWhiteSpace(Code) => "Bitte gib den 6-stelligen Code aus deiner App ein.",
        Step.Disable or Step.ReplaceRecoveryCodes when string.IsNullOrEmpty(Password) || string.IsNullOrWhiteSpace(Code) =>
            "Bitte gib dein Passwort und einen Code aus deiner App oder einen Wiederherstellungscode ein.",
        _ => null,
    };

    /// <summary>
    /// Shows why a request failed. A wrong code is cleared, so the next one can be typed right away.
    /// </summary>
    /// <returns>Whether it failed.</returns>
    private bool Fail(ApiResult result)
    {
        if (result.IsSuccess)
            return false;

        Error = result.ErrorMessage ?? "Das hat leider nicht geklappt. Bitte versuche es noch einmal.";
        if (result.ProblemType == HermesApiProblemTypeConstants.INVALID_TWO_FACTOR_CODE)
            Code = string.Empty;
        return true;
    }

    private void ShowStatus(bool isEnabled, int recoveryCodesLeft)
    {
        IsEnabled = isEnabled;
        RecoveryCodesLeft = recoveryCodesLeft;
    }

    private void GoTo(Step step)
    {
        CurrentStep = step;
        Password = string.Empty;
        Code = string.Empty;
        Error = null;
        Message = null;
    }
}

using Hermes.WebFrontend.Client.ApiModels;
using Hermes.WebFrontend.Client.Services.Api;
using Hermes.WebFrontend.Client.Services.Auth;
using Hermes.WebFrontend.Client.Services.Notifications;
using Microsoft.AspNetCore.Components;

namespace Hermes.WebFrontend.Client.ViewModels;

/// <summary>
/// ViewModel managing authentication credentials, form state, and login submission workflows.
/// </summary>
public sealed class LoginViewModel(
    UserSession session,
    NavigationManager navigation,
    IToastNotificationService toastService)
{
    /// <summary>Gets or sets the entered email address.</summary>
    public string Email { get; set; } = string.Empty;

    /// <summary>Gets or sets the entered plain-text password.</summary>
    public string Password { get; set; } = string.Empty;

    /// <summary>Gets or sets error feedback displayed to the user.</summary>
    public string? LoginError { get; set; }

    /// <summary>Gets or sets whether an authentication request is currently in flight.</summary>
    public bool IsBusy { get; set; }

    /// <summary>Gets or sets the page that the user wanted to open before they had to sign in.</summary>
    public string? ReturnUrl { get; set; }

    /// <summary>
    /// Gets whether the password was right and the user has turned on two-factor sign-in, so the page asks for a code.
    /// </summary>
    public bool IsCodeNeeded { get; private set; }

    /// <summary>Gets or sets the code from the authenticator app or a recovery code.</summary>
    public string Code { get; set; } = string.Empty;

    /// <summary>
    /// Opens the next page right away if the user is already signed in.
    /// </summary>
    public async Task InitializeAsync(CancellationToken cancellationToken = default)
    {
        if (await session.GetUserAsync(cancellationToken).ConfigureAwait(false) is not null)
            OpenNextPage();
    }

    /// <summary>
    /// Validates login inputs and submits authentication credentials to the API.
    /// </summary>
    public async Task<bool> LoginAsync(CancellationToken cancellationToken = default)
    {
        LoginError = null;
        if (!Email.Contains('@') || string.IsNullOrWhiteSpace(Password))
        {
            LoginError = "Bitte gib deine E-Mail-Adresse und dein Passwort ein.";
            return false;
        }

        if (IsCodeNeeded && string.IsNullOrWhiteSpace(Code))
        {
            LoginError = "Bitte gib den Code aus deiner Authenticator-App oder einen Wiederherstellungscode ein.";
            return false;
        }

        IsBusy = true;
        try
        {
            ApiResult result = await session.SignInAsync(
                new LoginRequestDto { Email = Email.Trim(), Password = Password, TwoFactorCode = IsCodeNeeded ? Code.Trim() : null },
                cancellationToken).ConfigureAwait(false);

            if (result.ProblemType == HermesApiProblemTypeConstants.TWO_FACTOR_REQUIRED)
            {
                // Not an error: the page now asks for the code and sends everything again.
                IsCodeNeeded = true;
                return false;
            }

            if (!result.IsSuccess)
            {
                LoginError = result.ErrorMessage ?? "Anmeldung fehlgeschlagen.";
                if (result.ProblemType == HermesApiProblemTypeConstants.INVALID_TWO_FACTOR_CODE)
                    Code = string.Empty;
                return false;
            }

            toastService.ShowSuccess("Erfolgreich angemeldet. Willkommen zurück!", "Login");
            OpenNextPage();
            return true;
        }
        finally
        {
            IsBusy = false;
        }
    }

    /// <summary>
    /// Goes back from the code to the email address and the password, e.g. to sign in with another account.
    /// </summary>
    public void ChangeCredentials()
    {
        IsCodeNeeded = false;
        Code = string.Empty;
        Password = string.Empty;
        LoginError = null;
    }

    /// <summary>
    /// Opens the page that the user wanted to open, or the start page. Other websites are not allowed. Otherwise, a link to
    /// the real login page could lead to a copy of Hermes that asks for the password again. This only opens the checked
    /// address, because browsers read some texts differently than .NET. For example, they treat "/\" like "//".
    /// </summary>
    private void OpenNextPage()
    {
        bool isAllowed = Uri.TryCreate(new Uri(navigation.BaseUri), ReturnUrl, out Uri? page)
            && page.AbsoluteUri.StartsWith(navigation.BaseUri, StringComparison.Ordinal);
        navigation.NavigateTo(isAllowed ? page!.AbsoluteUri : "/home", replace: true);
    }
}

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
    /// <summary>Gets or sets the entered username or email address.</summary>
    public string UserName { get; set; } = string.Empty;

    /// <summary>Gets or sets the entered plain-text password.</summary>
    public string Password { get; set; } = string.Empty;

    /// <summary>Gets or sets whether the password characters are revealed in plain text.</summary>
    public bool ShowLoginPassword { get; set; }

    /// <summary>Gets or sets error feedback displayed to the user.</summary>
    public string? LoginError { get; set; }

    /// <summary>Gets or sets whether an authentication request is currently in flight.</summary>
    public bool IsBusy { get; set; }

    /// <summary>
    /// Initializes the view state and redirects already authenticated users to the home dashboard.
    /// </summary>
    public async Task InitializeAsync(CancellationToken cancellationToken = default)
    {
        if (await session.GetUserAsync(cancellationToken).ConfigureAwait(false) is not null)
            navigation.NavigateTo("/home", forceLoad: false, replace: true);
    }

    /// <summary>
    /// Toggles the plain-text password visibility flag.
    /// </summary>
    public void TogglePasswordVisibility() => ShowLoginPassword = !ShowLoginPassword;

    /// <summary>
    /// Validates login inputs and submits authentication credentials to the API.
    /// </summary>
    public async Task<bool> LoginAsync(CancellationToken cancellationToken = default)
    {
        LoginError = null;
        if (string.IsNullOrWhiteSpace(UserName) || string.IsNullOrWhiteSpace(Password))
        {
            LoginError = "Bitte Benutzername und Passwort eingeben.";
            return false;
        }

        IsBusy = true;
        try
        {
            ApiResult result = await session.SignInAsync(
                new LoginRequestDto { NameOrEmail = UserName.Trim(), Password = Password },
                cancellationToken).ConfigureAwait(false);

            if (!result.IsSuccess)
            {
                LoginError = result.ErrorMessage ?? "Anmeldung fehlgeschlagen.";
                return false;
            }

            toastService.ShowSuccess("Erfolgreich angemeldet. Willkommen zurück!", "Login");
            navigation.NavigateTo("/home");
            return true;
        }
        finally
        {
            IsBusy = false;
        }
    }
}

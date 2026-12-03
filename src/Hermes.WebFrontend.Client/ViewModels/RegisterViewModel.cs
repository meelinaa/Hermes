using Hermes.WebFrontend.Client.ApiModels;
using Hermes.WebFrontend.Client.Services.Api;
using Hermes.WebFrontend.Client.Services.Auth;
using Hermes.WebFrontend.Client.Services.Notifications;
using Microsoft.AspNetCore.Components;
using Hermes.WebFrontend.Client.Services.TimeZones;

namespace Hermes.WebFrontend.Client.ViewModels;

/// <summary>
/// ViewModel managing account registration inputs, live password validation rules, and automatic login after signup.
/// </summary>
public sealed class RegisterViewModel(
    IAuthApiClient authApi,
    UserSession session,
    NavigationManager navigation,
    IToastNotificationService toastService,
    TimeProvider timeProvider)
{
    /// <summary>Gets or sets the desired username.</summary>
    public string Username { get; set; } = string.Empty;

    /// <summary>Gets or sets the user email address.</summary>
    public string Email { get; set; } = string.Empty;

    /// <summary>Gets or sets the chosen plain-text password.</summary>
    public string Password { get; set; } = string.Empty;

    /// <summary>Gets or sets error feedback displayed to the user.</summary>
    public string? RegisterError { get; set; }

    /// <summary>Gets or sets whether a registration request is currently being processed.</summary>
    public bool IsBusy { get; set; }

    /// <summary>Checks whether the entered email address is formatted correctly.</summary>
    public bool EmailFormatOk => EmailRules.IsValid(Email);

    /// <summary>Gets whether the email format error hint should be displayed.</summary>
    public bool ShowEmailFormatError => !string.IsNullOrWhiteSpace(Email) && !EmailFormatOk;

    /// <summary>Gets whether the registration form is valid and ready for submission.</summary>
    public bool CanRegister => !string.IsNullOrWhiteSpace(Username) && EmailFormatOk && PasswordRules.AreMet(Password);

    /// <summary>
    /// Initializes the view state and redirects already authenticated users to the home dashboard.
    /// </summary>
    public async Task InitializeAsync(CancellationToken cancellationToken = default)
    {
        if (await session.GetUserAsync(cancellationToken).ConfigureAwait(false) is not null)
            navigation.NavigateTo("/home", forceLoad: false, replace: true);
    }

    /// <summary>
    /// Validates registration details, creates the account, logs the user in, and redirects to dashboard.
    /// </summary>
    public async Task<bool> RegisterAsync(CancellationToken cancellationToken = default)
    {
        RegisterError = null;
        if (!CanRegister || IsBusy)
            return false;

        IsBusy = true;
        try
        {
            RegisterRequestDto regBody = new()
            {
                Name = Username.Trim(),
                Email = Email.Trim(),
                Password = Password,
                // The newsletters arrive at their times in the time zone of the browser. The profile can change it.
                TimeZone = IanaTimeZones.GetId(timeProvider.LocalTimeZone),
            };

            ApiResult<UserScopeDto> regResult = await authApi.RegisterAsync(regBody, cancellationToken).ConfigureAwait(false);
            if (!regResult.IsSuccess)
            {
                RegisterError = regResult.ErrorMessage ?? "Registrierung fehlgeschlagen.";
                return false;
            }

            ApiResult loginResult = await session.SignInAsync(
                new LoginRequestDto { Email = Email.Trim(), Password = Password },
                cancellationToken).ConfigureAwait(false);

            if (!loginResult.IsSuccess)
            {
                // The reason alone would sound as if there was no account. Users would then register again.
                RegisterError = "Dein Konto ist angelegt, aber die Anmeldung hat nicht geklappt. Bitte melde dich auf der Anmeldeseite an.";
                return false;
            }

            toastService.ShowSuccess("Konto erfolgreich erstellt! Willkommen bei Hermes.", "Registrierung");
            navigation.NavigateTo("/home", replace: true);
            return true;
        }
        finally
        {
            IsBusy = false;
        }
    }
}

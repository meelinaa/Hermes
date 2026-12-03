using System.Globalization;
using Hermes.WebFrontend.Client.ApiModels;
using Hermes.WebFrontend.Client.Services.Api;
using Hermes.WebFrontend.Client.Services.Auth;

namespace Hermes.WebFrontend.Client.ViewModels;

/// <summary>
/// Sets a new password with the link from the mail. The link contains the user and the secret behind "#", so they never reach
/// a server log. The page removes them from the address as soon as it has read them.
/// </summary>
public sealed class ResetPasswordViewModel(IAuthApiClient authApi)
{
    private int _userId;
    private string _token = string.Empty;

    /// <summary>Gets or sets the new password.</summary>
    public string Password { get; set; } = string.Empty;

    /// <summary>Gets whether the link contained a user and a secret.</summary>
    public bool HasLink { get; private set; }

    /// <summary>Gets whether the new password is being saved.</summary>
    public bool IsBusy { get; private set; }

    /// <summary>Gets whether the new password was saved.</summary>
    public bool IsDone { get; private set; }

    /// <summary>Gets whether the link does not work any more, so the user needs a new one.</summary>
    public bool NeedsNewLink { get; private set; }

    /// <summary>Gets why saving failed, or <see langword="null"/>.</summary>
    public string? Error { get; private set; }

    /// <summary>Gets whether the password meets the rules, so it can be saved.</summary>
    public bool CanSave => HasLink && !IsBusy && PasswordRules.AreMet(Password);

    /// <summary>
    /// Reads the user and the secret from the part of the link behind "#", e.g. "user=42&amp;token=…". Forgets everything from
    /// the previous link, so a newer one can be used on the same page.
    /// </summary>
    /// <param name="fragment">The part behind "#", with or without "#".</param>
    public void ReadLink(string? fragment)
    {
        Dictionary<string, string> values = (fragment ?? string.Empty)
            .TrimStart('#')
            .Split('&', StringSplitOptions.RemoveEmptyEntries)
            .Select(part => part.Split('=', 2))
            .Where(pair => pair.Length == 2)
            .GroupBy(pair => pair[0], StringComparer.Ordinal)
            .ToDictionary(group => group.Key, group => Uri.UnescapeDataString(group.First()[1]), StringComparer.Ordinal);

        IsDone = false;
        NeedsNewLink = false;
        Error = null;
        Password = string.Empty;

        HasLink = values.TryGetValue("user", out string? user)
            && int.TryParse(user, NumberStyles.None, CultureInfo.InvariantCulture, out _userId)
            && _userId > 0
            && values.TryGetValue("token", out string? token)
            && !string.IsNullOrWhiteSpace(token);
        _token = HasLink ? values["token"] : string.Empty;
    }

    /// <summary>
    /// Saves the new password. Afterwards, <see cref="IsDone"/> or <see cref="Error"/> is set.
    /// </summary>
    /// <param name="cancellationToken">A token to observe while waiting for the task to complete.</param>
    public async Task SaveAsync(CancellationToken cancellationToken = default)
    {
        if (!CanSave)
            return;

        Error = null;
        IsBusy = true;
        try
        {
            ApiResult result = await authApi.ResetPasswordAsync(
                new PasswordResetRequestDto { UserId = _userId, Token = _token, NewPassword = Password },
                cancellationToken).ConfigureAwait(false);
            if (result.IsSuccess)
            {
                IsDone = true;
                Password = string.Empty;
                return;
            }

            NeedsNewLink = result.ProblemType == HermesApiProblemTypeConstants.PASSWORD_RESET_LINK_INVALID;
            Error = result.ErrorMessage ?? "Das hat nicht geklappt. Bitte versuche es noch einmal.";
        }
        finally
        {
            IsBusy = false;
        }
    }
}

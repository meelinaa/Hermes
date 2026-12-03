using Hermes.WebFrontend.Client.Services.Api;

namespace Hermes.WebFrontend.Client.ViewModels;

/// <summary>
/// "Forgot password": asks for a mail with a link for a new password. The page says the same for every address, like the API,
/// so nobody learns which addresses have an account.
/// </summary>
public sealed class ForgotPasswordViewModel(IAuthApiClient authApi)
{
    /// <summary>Gets or sets the address of the account.</summary>
    public string Email { get; set; } = string.Empty;

    /// <summary>Gets whether the request is being sent.</summary>
    public bool IsBusy { get; private set; }

    /// <summary>Gets the address to which the link was sent, if there is an account with it.</summary>
    public string? SentTo { get; private set; }

    /// <summary>Gets why the request failed, or <see langword="null"/>.</summary>
    public string? Error { get; private set; }

    /// <summary>
    /// Sends the request. Afterwards, <see cref="SentTo"/> or <see cref="Error"/> is set.
    /// </summary>
    /// <param name="cancellationToken">A token to observe while waiting for the task to complete.</param>
    public async Task RequestAsync(CancellationToken cancellationToken = default)
    {
        Error = null;
        string email = Email.Trim();
        if (!email.Contains('@', StringComparison.Ordinal))
        {
            Error = "Bitte gib die E-Mail-Adresse deines Kontos ein.";
            return;
        }

        IsBusy = true;
        try
        {
            ApiResult result = await authApi.RequestPasswordResetAsync(email, cancellationToken).ConfigureAwait(false);
            if (result.IsSuccess)
                SentTo = email;
            else
                Error = result.ErrorMessage ?? "Das hat nicht geklappt. Bitte versuche es noch einmal.";
        }
        finally
        {
            IsBusy = false;
        }
    }
}

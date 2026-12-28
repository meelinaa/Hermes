namespace Hermes.WebFrontend.Client.ViewModels;

/// <summary>
/// Deletes the account of the user after they have confirmed this with their password.
/// </summary>
public sealed class DeleteAccountViewModel(IUserApiClient userApi, UserSession session)
{
    /// <summary>Gets whether the dialog is open.</summary>
    public bool IsOpen { get; private set; }

    /// <summary>Gets whether the account is being deleted.</summary>
    public bool IsDeleting { get; private set; }

    /// <summary>Gets or sets the password that the user has entered.</summary>
    public string Password { get; set; } = string.Empty;

    /// <summary>Gets why the account could not be deleted, or <see langword="null"/>.</summary>
    public string? Error { get; private set; }

    /// <summary>
    /// Opens the dialog.
    /// </summary>
    public void Open()
    {
        Error = null;
        IsOpen = true;
    }

    /// <summary>
    /// Closes the dialog and forgets the password. Does nothing while the account is being deleted.
    /// </summary>
    public void Close()
    {
        if (IsDeleting)
            return;

        IsOpen = false;
        Password = string.Empty;
        Error = null;
    }

    /// <summary>
    /// Permanently deletes the account and signs out. This needs the password.
    /// </summary>
    /// <param name="userId">The user, or <see langword="null"/> if nobody is signed in.</param>
    /// <param name="cancellationToken">Cancels the request.</param>
    /// <returns>Whether the account has been deleted.</returns>
    public async Task<bool> ConfirmAsync(int? userId, CancellationToken cancellationToken = default)
    {
        if (IsDeleting)
            return false;

        if (userId is null || Password.Length == 0)
        {
            Error = userId is null ? Texts.SignInAgain : Texts.AccountDeletePasswordMissing;
            return false;
        }

        Error = null;
        IsDeleting = true;

        try
        {
            ApiResult result = await userApi.DeleteAccountAsync(userId.Value, Password, cancellationToken).ConfigureAwait(false);
            if (!result.IsSuccess)
            {
                Error = result.ErrorMessage;
                return false;
            }

            IsOpen = false;
            Password = string.Empty;
            await session.TrySignOutAsync().ConfigureAwait(false);
            return true;
        }
        finally
        {
            IsDeleting = false;
        }
    }
}

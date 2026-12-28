namespace Hermes.WebFrontend.Client.ViewModels;

/// <summary>
/// Signs the user out on all devices.
/// </summary>
public sealed class SessionsViewModel(UserSession session)
{
    /// <summary>Gets whether signing out is in progress.</summary>
    public bool IsSigningOut { get; private set; }

    /// <summary>Gets the message if signing out failed, or <see langword="null"/>.</summary>
    public string? Error { get; private set; }

    /// <summary>
    /// Signs out on all devices. If this fails, an error message is shown.
    /// </summary>
    public async Task SignOutEverywhereAsync()
    {
        if (IsSigningOut)
            return;

        Error = null;
        IsSigningOut = true;

        try
        {
            if (!await session.TrySignOutEverywhereAsync().ConfigureAwait(false))
                Error = Texts.SignOutFailed;
        }
        finally
        {
            IsSigningOut = false;
        }
    }
}

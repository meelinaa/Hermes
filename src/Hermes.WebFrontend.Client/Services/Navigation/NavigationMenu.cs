namespace Hermes.WebFrontend.Client.Services.Navigation;

/// <summary>
/// Whether the burger menu is open on small screens. It covers the top of the page, so it closes as soon as the user goes
/// on in the page, e.g. with Tab or a click. Otherwise, the user would work in fields that they cannot see.
/// </summary>
public sealed class NavigationMenu
{
    /// <summary>Raised when the menu opens or closes.</summary>
    public event Action? Changed;

    /// <summary>Gets whether the menu is open.</summary>
    public bool IsOpen { get; private set; }

    /// <summary>Opens the menu, or closes it if it is open.</summary>
    public void Toggle()
    {
        IsOpen = !IsOpen;
        Changed?.Invoke();
    }

    /// <summary>Closes the menu if it is open.</summary>
    public void Close()
    {
        if (!IsOpen)
            return;
        IsOpen = false;
        Changed?.Invoke();
    }
}

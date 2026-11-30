namespace Hermes.WebFrontend.Client.Services.Notifications;

/// <summary>
/// Shows short messages, e.g. after saving. Errors stay until the user closes them. The others disappear on their own.
/// </summary>
public interface IToastNotificationService
{
    /// <summary>Gets the messages that are shown now.</summary>
    IReadOnlyList<ToastMessage> Toasts { get; }

    /// <summary>Occurs if a message was added or removed.</summary>
    event Action? OnChange;

    /// <summary>Shows a message. If the same message is already shown, it replaces it.</summary>
    void Show(string message, string? title = null, ToastNotificationLevel level = ToastNotificationLevel.Info);

    /// <summary>Shows that something was successful.</summary>
    void ShowSuccess(string message, string? title = null);

    /// <summary>Shows an error.</summary>
    void ShowError(string message, string? title = null);

    /// <summary>Shows a warning.</summary>
    void ShowWarning(string message, string? title = null);

    /// <summary>Shows a piece of information.</summary>
    void ShowInfo(string message, string? title = null);

    /// <summary>Removes a message.</summary>
    void Dismiss(Guid id);

    /// <summary>Keeps all messages until <see cref="Resume"/> is called, e.g. while the user reads one of them.</summary>
    void Pause();

    /// <summary>Lets messages disappear again. Each one stays for its whole time once more.</summary>
    void Resume();
}

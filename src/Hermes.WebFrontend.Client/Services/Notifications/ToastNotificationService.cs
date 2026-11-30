namespace Hermes.WebFrontend.Client.Services.Notifications;

/// <summary>
/// Keeps the messages in memory, and removes them in time. Errors stay until the user closes them (A11Y-6), so people who
/// need more time for reading do not miss them.
/// </summary>
public sealed class ToastNotificationService(TimeProvider timeProvider) : IToastNotificationService, IDisposable
{
    /// <summary>How long messages are shown, except for errors.</summary>
    public static readonly TimeSpan DisplayTime = TimeSpan.FromSeconds(8);

    private readonly List<ToastMessage> _toasts = [];
    private readonly Dictionary<Guid, ITimer> _timers = [];
    private readonly Lock _lock = new();
    private bool _isPaused;

    /// <inheritdoc />
    public IReadOnlyList<ToastMessage> Toasts
    {
        get
        {
            lock (_lock)
                return [.. _toasts];
        }
    }

    /// <inheritdoc />
    public event Action? OnChange;

    /// <inheritdoc />
    public void Show(string message, string? title = null, ToastNotificationLevel level = ToastNotificationLevel.Info)
    {
        if (string.IsNullOrWhiteSpace(message))
            return;

        ToastMessage toast = new() { Message = message.Trim(), Title = title?.Trim(), Level = level };
        lock (_lock)
        {
            // For example, the same error can occur several times. It is a new message, so screen readers read it again.
            if (_toasts.Find(other => other.Message == toast.Message && other.Title == toast.Title && other.Level == level) is { } same)
                Remove(same.Id);

            _toasts.Add(toast);
            StartTimer(toast);
        }

        OnChange?.Invoke();
    }

    /// <inheritdoc />
    public void ShowSuccess(string message, string? title = null) => Show(message, title, ToastNotificationLevel.Success);

    /// <inheritdoc />
    public void ShowError(string message, string? title = null) => Show(message, title, ToastNotificationLevel.Error);

    /// <inheritdoc />
    public void ShowWarning(string message, string? title = null) => Show(message, title, ToastNotificationLevel.Warning);

    /// <inheritdoc />
    public void ShowInfo(string message, string? title = null) => Show(message, title, ToastNotificationLevel.Info);

    /// <inheritdoc />
    public void Dismiss(Guid id)
    {
        lock (_lock)
        {
            if (!Remove(id))
                return;
        }

        OnChange?.Invoke();
    }

    /// <inheritdoc />
    public void Pause()
    {
        lock (_lock)
        {
            _isPaused = true;
            StopTimers();
        }
    }

    /// <inheritdoc />
    public void Resume()
    {
        lock (_lock)
        {
            if (!_isPaused)
                return;

            _isPaused = false;
            _toasts.ForEach(StartTimer);
        }
    }

    /// <summary>Removes all messages and stops their timers.</summary>
    public void Dispose()
    {
        lock (_lock)
        {
            StopTimers();
            _toasts.Clear();
        }
    }

    private bool Remove(Guid id)
    {
        if (_timers.Remove(id, out ITimer? timer))
            timer.Dispose();

        return _toasts.RemoveAll(toast => toast.Id == id) > 0;
    }

    private void StartTimer(ToastMessage toast)
    {
        if (!_isPaused && toast.Level != ToastNotificationLevel.Error)
            _timers[toast.Id] = timeProvider.CreateTimer(_ => Dismiss(toast.Id), null, DisplayTime, Timeout.InfiniteTimeSpan);
    }

    private void StopTimers()
    {
        foreach (ITimer timer in _timers.Values)
            timer.Dispose();

        _timers.Clear();
    }
}

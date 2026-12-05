namespace Hermes.WebFrontend.Client.Services.User;

/// <summary>
/// Benachrichtigt Abonnenten (z. B. Home), wenn das Profil per API geändert wurde, damit UI und HTTP-Daten neu geladen werden.
/// WebAssembly hat nur einen Thread, deshalb braucht die Liste keine Sperre.
/// </summary>
public sealed class UserProfileRefreshStore(ILogger<UserProfileRefreshStore> logger)
{
    private readonly List<Func<Task>> _handlers = [];

    /// <summary>Registers a refresh callback listener if it is not already registered.</summary>
    public void Subscribe(Func<Task> handler)
    {
        if (!_handlers.Contains(handler))
            _handlers.Add(handler);
    }

    /// <summary>Unregisters a previously registered refresh callback listener.</summary>
    public void Unsubscribe(Func<Task> handler) => _handlers.Remove(handler);

    /// <summary>
    /// Invokes all registered listeners in sequence. A listener that fails does not stop the others; its error is logged.
    /// </summary>
    public async Task NotifyAsync()
    {
        // A copy, because a listener may unsubscribe while the others run.
        foreach (Func<Task> handler in _handlers.ToList())
        {
            try
            {
                await handler().ConfigureAwait(false);
            }
            catch (Exception exception)
            {
                logger.LogWarning(exception, "A page could not reload the changed profile.");
            }
        }
    }
}

namespace Hermes.Application.Ports.Outbound.Persistence;

/// <summary>
/// A newsletter subscription that nobody else can change until this change ends, so no change gets lost (L7).
/// <see cref="SaveAsync"/> saves it. Without it, disposing the change discards it.
/// </summary>
public interface INewsletterSubscriptionChange : IAsyncDisposable
{
    /// <summary>The latest version of the subscription. Changes to it are saved by <see cref="SaveAsync"/>.</summary>
    NewsletterSubscription Newsletter { get; }

    /// <summary>Saves the subscription and ends the change.</summary>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    Task SaveAsync(CancellationToken cancellationToken = default);
}

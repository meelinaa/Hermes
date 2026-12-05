namespace Hermes.Infrastructure.Adapters.Outbound.Persistence.Repositories;

/// <summary>
/// A newsletter subscription that is locked in a transaction until it is saved or the change is disposed.
/// </summary>
internal sealed class NewsletterSubscriptionChange(
    HermesDbContext db, IDbContextTransaction transaction, NewsletterSubscription newsletter) : INewsletterSubscriptionChange
{
    /// <inheritdoc />
    public NewsletterSubscription Newsletter { get; } = newsletter;

    /// <inheritdoc />
    public async Task SaveAsync(CancellationToken cancellationToken = default)
    {
        db.NewsletterSubscriptions.Update(Newsletter);
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
    }

    /// <summary>
    /// Ends the transaction. Without <see cref="SaveAsync"/>, it is rolled back, which also releases the lock.
    /// </summary>
    public ValueTask DisposeAsync() => transaction.DisposeAsync();
}

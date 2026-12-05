namespace Hermes.Infrastructure.Adapters.Outbound.Persistence.Outbox;

/// <summary>
/// EF Core adapter for <see cref="IOutboxStore"/> backed by <see cref="HermesDbContext.OutboxMessages"/>.
/// </summary>
internal sealed class EfOutboxStore(HermesDbContext db) : IOutboxStore
{
    /// <inheritdoc />
    public async Task ProcessPendingAsync(
        int batchSize,
        int maxRetryCount,
        DateTime createdUntilUtc,
        Func<OutboxMessage, Task> processAsync,
        CancellationToken cancellationToken = default)
    {
        // READ COMMITTED: the default would also lock the gaps between the messages, so registrations would have to wait.
        await using IDbContextTransaction transaction = await db.Database
            .BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken);

        List<OutboxMessage> messages = await db.OutboxMessages
            .FromSqlRaw(
                SqlStatements.SelectPendingOutboxMessagesForUpdate,
                new MySqlParameter("createdUntilUtc", createdUntilUtc),
                new MySqlParameter("maxRetryCount", maxRetryCount),
                new MySqlParameter("batchSize", batchSize))
            .ToListAsync(cancellationToken);

        foreach (OutboxMessage message in messages)
        {
            if (cancellationToken.IsCancellationRequested)
                break;

            await processAsync(message);
        }

        // Also when the worker stops, so it does not process the finished messages again.
        await db.SaveChangesAsync(CancellationToken.None);
        await transaction.CommitAsync(CancellationToken.None);
    }

    /// <inheritdoc />
    public Task<int> DeleteFinishedAsync(DateTime createdBeforeUtc, int maxRetryCount, CancellationToken cancellationToken = default) =>
        db.OutboxMessages
            .Where(message => message.CreatedAtUtc < createdBeforeUtc)
            .Where(message => message.ProcessedAtUtc != null || message.RetryCount >= maxRetryCount)
            .ExecuteDeleteAsync(cancellationToken);
}

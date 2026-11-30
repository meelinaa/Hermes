using System.Data;
using Hermes.Application.Ports.Outbound.Persistence;
using Hermes.Domain.Entities;
using Hermes.Infrastructure.Adapters.Outbound.Persistence.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace Hermes.Infrastructure.Adapters.Outbound.Persistence.Outbox;

/// <summary>
/// EF Core adapter for <see cref="IOutboxStore"/> backed by <see cref="HermesDbContext.OutboxMessages"/>.
/// </summary>
public sealed class EfOutboxStore(HermesDbContext db) : IOutboxStore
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
            .BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken)
            .ConfigureAwait(false);

        List<OutboxMessage> messages = await db.OutboxMessages
            .FromSql($"""
                SELECT * FROM outbox_messages
                WHERE ProcessedAtUtc IS NULL AND CreatedAtUtc <= {createdUntilUtc} AND RetryCount < {maxRetryCount}
                ORDER BY CreatedAtUtc
                LIMIT {batchSize}
                FOR UPDATE SKIP LOCKED
                """)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        foreach (OutboxMessage message in messages)
        {
            if (cancellationToken.IsCancellationRequested)
                break;

            await processAsync(message).ConfigureAwait(false);
        }

        // Also when the worker stops, so it does not process the finished messages again.
        await db.SaveChangesAsync(CancellationToken.None).ConfigureAwait(false);
        await transaction.CommitAsync(CancellationToken.None).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public Task<int> DeleteFinishedAsync(DateTime createdBeforeUtc, int maxRetryCount, CancellationToken cancellationToken = default) =>
        db.OutboxMessages
            .Where(message => message.CreatedAtUtc < createdBeforeUtc)
            .Where(message => message.ProcessedAtUtc != null || message.RetryCount >= maxRetryCount)
            .ExecuteDeleteAsync(cancellationToken);
}

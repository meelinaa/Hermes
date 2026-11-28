using Hermes.Domain.Entities;
using Hermes.Infrastructure.Adapters.Outbound.Persistence.Data;
using Microsoft.EntityFrameworkCore;
using Hermes.Application.Ports.Outbound.Persistence;

namespace Hermes.Infrastructure.Adapters.Outbound.Persistence.Outbox;

/// <summary>
/// EF Core adapter for <see cref="IOutboxStore"/> backed by <see cref="HermesDbContext.OutboxMessages"/>.
/// </summary>
public sealed class EfOutboxStore(HermesDbContext db) : IOutboxStore
{
    /// <inheritdoc />
    public async Task<IReadOnlyList<OutboxMessage>> GetPendingAsync(int batchSize, int maxRetryCount, CancellationToken cancellationToken = default)
    {
        return await db.OutboxMessages
            .Where(msg => msg.ProcessedAtUtc == null && msg.RetryCount < maxRetryCount)
            .OrderBy(msg => msg.CreatedAtUtc)
            .Take(batchSize)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
    }

    /// <inheritdoc />
    public Task SaveChangesAsync(CancellationToken cancellationToken = default) =>
        db.SaveChangesAsync(cancellationToken);
}

using Hermes.Domain.Entities;

namespace Hermes.Application.Ports.Outbound.Persistence;

/// <summary>
/// Outbound persistence port for the transactional outbox.
/// Loads pending <see cref="OutboxMessage"/> records and persists their state transitions (processed / failed).
/// </summary>
public interface IOutboxStore
{
    /// <summary>
    /// Returns unprocessed outbox messages that have not exhausted their retry budget, ordered by creation time.
    /// The returned entities are tracked, so state changes are persisted by <see cref="SaveChangesAsync"/>.
    /// </summary>
    /// <param name="batchSize">The maximum number of messages to return.</param>
    /// <param name="maxRetryCount">Messages with a retry count greater than or equal to this value are skipped (dead-lettered).</param>
    /// <param name="cancellationToken">A token to observe while waiting for the async operation to complete.</param>
    Task<IReadOnlyList<OutboxMessage>> GetPendingAsync(int batchSize, int maxRetryCount, CancellationToken cancellationToken = default);

    /// <summary>
    /// Persists all state changes made to messages returned by <see cref="GetPendingAsync"/>.
    /// </summary>
    /// <param name="cancellationToken">A token to observe while waiting for the async operation to complete.</param>
    Task SaveChangesAsync(CancellationToken cancellationToken = default);
}

using Hermes.Domain.Entities;

namespace Hermes.Application.Ports.Outbound.Persistence;

/// <summary>
/// Outbound persistence port for the messages in the transactional outbox.
/// </summary>
public interface IOutboxStore
{
    /// <summary>
    /// Processes pending messages, starting with the oldest one, and then saves their new state. While they are being
    /// processed, other calls skip them, e.g. those of other workers. If the operation is canceled, the remaining messages
    /// stay pending.
    /// </summary>
    /// <param name="batchSize">How many messages are processed at most.</param>
    /// <param name="maxRetryCount">Messages that failed this many times are skipped.</param>
    /// <param name="createdUntilUtc">Newer messages are skipped.</param>
    /// <param name="processAsync">Processes a message and changes its state. Must not throw exceptions.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    Task ProcessPendingAsync(
        int batchSize,
        int maxRetryCount,
        DateTime createdUntilUtc,
        Func<OutboxMessage, Task> processAsync,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Deletes messages that will not be processed any more.
    /// </summary>
    /// <param name="createdBeforeUtc">Newer messages are kept.</param>
    /// <param name="maxRetryCount">Messages that failed this many times are not processed any more.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>The number of deleted messages.</returns>
    Task<int> DeleteFinishedAsync(DateTime createdBeforeUtc, int maxRetryCount, CancellationToken cancellationToken = default);
}

// Hangfire stores this type with its namespace, so the namespace does not contain the folder "Jobs" (JobContractTests).
namespace Hermes.Application.Ports.Inbound;

/// <summary>
/// Inbound port for the transactional outbox.
/// </summary>
public interface IOutboxMessageProcessor
{
    /// <summary>
    /// Handles the events of pending messages that could not be handled right after they were saved.
    /// </summary>
    /// <param name="batchSize">How many messages are processed at most.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>The number of successfully handled events.</returns>
    Task<int> ProcessPendingMessagesAsync(int batchSize = 20, CancellationToken cancellationToken = default);

    /// <summary>
    /// Deletes old messages that have been processed or have failed too often.
    /// </summary>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>The number of deleted messages.</returns>
    Task<int> DeleteFinishedMessagesAsync(CancellationToken cancellationToken = default);
}

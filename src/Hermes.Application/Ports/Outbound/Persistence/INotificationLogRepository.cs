using Hermes.Domain.Entities;

namespace Hermes.Application.Ports.Outbound.Persistence;

/// <summary>
/// Outbound port for persisting, querying, reserving, and updating notification audit logs.
/// </summary>
public interface INotificationLogRepository
{
    /// <summary>
    /// Updates an existing notification log entity (e.g. status transitions).
    /// </summary>
    /// <param name="log">The log entity with updated values.</param>
    /// <param name="cancellationToken">A cancellation token.</param>
    ValueTask UpdateNotificationLogAsync(NotificationLog log, CancellationToken cancellationToken = default);

    /// <summary>
    /// Attempts to atomically reserve a notification delivery slot or reclaim an expired pending lease.
    /// </summary>
    /// <param name="log">The proposed pending notification log entry.</param>
    /// <param name="leaseDuration">The duration after which an uncompleted pending log is eligible for reclaim.</param>
    /// <param name="cancellationToken">A cancellation token.</param>
    /// <returns>The outcome of the slot reservation.</returns>
    ValueTask<SlotReservationResult> TryReserveSlotAsync(NotificationLog log, TimeSpan leaseDuration, CancellationToken cancellationToken = default);

    /// <summary>
    /// Reaps stale uncompleted pending notification logs and marks them as failed.
    /// </summary>
    /// <param name="olderThan">The threshold duration beyond which pending entries are considered abandoned.</param>
    /// <param name="cancellationToken">A cancellation token.</param>
    /// <returns>The number of reaped log entries.</returns>
    ValueTask<int> ReapStalePendingNotificationsAsync(TimeSpan olderThan, CancellationToken cancellationToken = default);

    /// <summary>
    /// Deletes all entries that were created at this time or earlier.
    /// </summary>
    /// <param name="cutoffUtc">The time in UTC.</param>
    /// <param name="cancellationToken">A cancellation token.</param>
    /// <returns>The number of deleted entries.</returns>
    ValueTask<int> DeleteUpToAsync(DateTime cutoffUtc, CancellationToken cancellationToken = default);
}

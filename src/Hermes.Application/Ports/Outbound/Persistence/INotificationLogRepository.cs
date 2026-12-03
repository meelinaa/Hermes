using Hermes.Domain.Entities;
using Hermes.Domain.ValueObjects;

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
    /// Reserves a delivery slot for exactly one job. If a previous delivery failed or stopped, it is reopened while it has
    /// attempts left (<see cref="NotificationLog.MAX_DELIVERY_ATTEMPTS"/>).
    /// </summary>
    /// <param name="log">The proposed pending notification log entry.</param>
    /// <param name="leaseDuration">How long a delivery is reserved. If it takes longer, it has stopped and counts as failed.</param>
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

    /// <summary>
    /// Returns the deliveries of a newsletter, the latest planned time first. The entries are not tracked.
    /// </summary>
    /// <param name="userId">The owner of the newsletter.</param>
    /// <param name="newsId">The newsletter.</param>
    /// <param name="skip">How many of the latest deliveries to leave out.</param>
    /// <param name="take">The most deliveries to return.</param>
    /// <param name="cancellationToken">A cancellation token.</param>
    /// <returns>The deliveries.</returns>
    ValueTask<IReadOnlyList<NotificationLog>> GetNewsletterDeliveriesAsync(
        UserId userId,
        NewsletterId newsId,
        int skip,
        int take,
        CancellationToken cancellationToken = default);
}

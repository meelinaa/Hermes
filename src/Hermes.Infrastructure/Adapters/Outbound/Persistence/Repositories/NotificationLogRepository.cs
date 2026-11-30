using Hermes.Domain.Entities;
using Hermes.Domain.Enums;
using Hermes.Domain.Exceptions;
using Hermes.Infrastructure.Adapters.Outbound.Persistence.Data;
using Hermes.Infrastructure.Adapters.Outbound.Persistence.Validators;
using Microsoft.EntityFrameworkCore;
using MySqlConnector;
using Hermes.Application.Ports.Outbound.Persistence;

namespace Hermes.Infrastructure.Adapters.Outbound.Persistence.Repositories;

/// <summary>
/// Infrastructure adapter for persisting, updating, and atomically reserving notification audit logs.
/// </summary>
internal sealed class NotificationLogRepository(HermesDbContext db, TimeProvider timeProvider) : INotificationLogRepository
{
    /// <inheritdoc />
    public async ValueTask UpdateNotificationLogAsync(NotificationLog log, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(log);
        if (log.Id <= 0)
            throw new ArgumentException("NotificationLog id must be greater than zero for updates.", nameof(log));

        db.NotificationLogs.Update(log);
        await db.SaveChangesAsync(cancellationToken);
    }

    /// <inheritdoc />
    public async ValueTask<SlotReservationResult> TryReserveSlotAsync(
        NotificationLog log,
        TimeSpan leaseDuration,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(log);
        if (log.Id != 0)
            throw new ArgumentException("New reservation must have id 0.", nameof(log));

        var existsResult = await UserExistenceValidator.EnsureExistsAsync(db, log.UserId, cancellationToken);
        if (existsResult.IsFailed)
            throw new UserNotFoundException(existsResult.Errors[0].Message);

        DateTime nowUtc = timeProvider.GetUtcNow().UtcDateTime;
        DateTime staleThresholdUtc = nowUtc - leaseDuration;

        try
        {
            await db.NotificationLogs.AddAsync(log, cancellationToken);
            await db.SaveChangesAsync(cancellationToken);
            return SlotReservationResult.NewReservation(log);
        }
        catch (DbUpdateException exception) when (
            exception.InnerException is MySqlException { ErrorCode: MySqlErrorCode.DuplicateKeyEntry })
        {
            // Detach failed entity to keep DbContext clean
            db.Entry(log).State = EntityState.Detached;

            NotificationLog? existing = await db.NotificationLogs
                .FirstOrDefaultAsync(
                    n => n.UserId == log.UserId
                         && n.NewsId == log.NewsId
                         && n.Channel == log.Channel
                         && n.ScheduledSlotUtc == log.ScheduledSlotUtc,
                    cancellationToken);

            if (existing is null)
                return SlotReservationResult.ActiveLease();

            if (existing.Status == NotificationStatus.Sent)
                return SlotReservationResult.AlreadySent();

            if (existing.Status == NotificationStatus.Skipped)
                return SlotReservationResult.AlreadySkipped();

            if (existing.Status == NotificationStatus.Pending)
            {
                if (existing.CreatedAtUtc > staleThresholdUtc)
                {
                    // In-flight active delivery; do not steal lease
                    return SlotReservationResult.ActiveLease();
                }

                // The lease has expired; attempt atomic Compare-And-Swap (CAS) update
                int affectedRows = await db.NotificationLogs
                    .Where(n => n.Id == existing.Id && n.Status == NotificationStatus.Pending && n.CreatedAtUtc <= staleThresholdUtc)
                    .ExecuteUpdateAsync(setters => setters
                        .SetProperty(n => n.CreatedAtUtc, nowUtc)
                        .SetProperty(n => n.RetryCount, n => n.RetryCount + 1),
                        cancellationToken);

                if (affectedRows == 1)
                {
                    existing.ReclaimLease(nowUtc);
                    return SlotReservationResult.Reclaimed(existing);
                }

                // Lost CAS race to another worker
                return SlotReservationResult.ActiveLease();
            }

            // Failed: a transient error (SMTP, news API) must not be final. Reopen atomically while attempts are left.
            if (!existing.CanRetryDelivery)
                return SlotReservationResult.RetryLimitReached();

            int reopenedRows = await db.NotificationLogs
                .Where(n => n.Id == existing.Id
                    && n.Status == NotificationStatus.Failed
                    && n.RetryCount < NotificationLog.MAX_DELIVERY_ATTEMPTS)
                .ExecuteUpdateAsync(setters => setters
                    .SetProperty(n => n.Status, NotificationStatus.Pending)
                    .SetProperty(n => n.CreatedAtUtc, nowUtc)
                    .SetProperty(n => n.NextRetryAt, (DateTime?)null),
                    cancellationToken);

            if (reopenedRows == 1)
            {
                existing.ReopenForRetry(nowUtc);
                return SlotReservationResult.Reclaimed(existing);
            }

            // Another worker reopened it first
            return SlotReservationResult.ActiveLease();
        }
    }

    /// <inheritdoc />
    public async ValueTask<int> ReapStalePendingNotificationsAsync(TimeSpan olderThan, CancellationToken cancellationToken = default)
    {
        DateTime cutoffUtc = timeProvider.GetUtcNow().UtcDateTime - olderThan;

        // Same semantics as MarkAsFailed: a crashed attempt counts towards NotificationLog.MAX_DELIVERY_ATTEMPTS.
        return await db.NotificationLogs
            .Where(n => n.Status == NotificationStatus.Pending && n.CreatedAtUtc <= cutoffUtc)
            .ExecuteUpdateAsync(setters => setters
                .SetProperty(n => n.Status, NotificationStatus.Failed)
                .SetProperty(n => n.ErrorMessage, "Worker lease expired before completion")
                .SetProperty(n => n.RetryCount, n => n.RetryCount + 1),
                cancellationToken);
    }

    /// <inheritdoc />
    public async ValueTask<int> DeleteUpToAsync(DateTime cutoffUtc, CancellationToken cancellationToken = default) =>
        await db.NotificationLogs
            .Where(log => log.CreatedAtUtc <= cutoffUtc)
            .ExecuteDeleteAsync(cancellationToken);
}

using Hermes.Application.Logging;
using Hermes.Application.Ports.Inbound;
using Microsoft.Extensions.Logging;
using Hermes.Application.Ports.Outbound.Persistence;

namespace Hermes.Application.Services.NotificationLogs;

/// <summary>
/// Use case that reaps abandoned, stale pending notification records.
/// Prevents stuck-pending states from causing silent digest loss.
/// </summary>
public sealed class StaleNotificationReaperService(
    INotificationLogRepository notificationLogs,
    ILogger<StaleNotificationReaperService> logger) : IStaleNotificationReaper
{
    /// <summary>
    /// Pending notifications older than this threshold are considered abandoned.
    /// </summary>
    public static readonly TimeSpan StaleThreshold = TimeSpan.FromMinutes(5);

    /// <inheritdoc />
    public async Task<int> RunAsync(CancellationToken cancellationToken = default)
    {
        logger.LogReaperStart(StaleThreshold);

        int reapedCount = await notificationLogs
            .ReapStalePendingNotificationsAsync(StaleThreshold, cancellationToken)
            .ConfigureAwait(false);

        if (reapedCount > 0)
            logger.LogReaped(reapedCount);
        else
            logger.LogNothingReaped();

        return reapedCount;
    }
}

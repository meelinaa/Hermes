using Hermes.Application.Ports.Inbound;
using Hermes.Application.Ports.Outbound.Persistence;
using Microsoft.Extensions.Logging;

namespace Hermes.Application.Services.Maintenance;

/// <summary>
/// Use case that deletes the tokens of ended sessions and the log of old deliveries.
/// </summary>
public sealed class OldDataCleanupService(
    IRefreshTokenRepository refreshTokens,
    INotificationLogRepository notificationLogs,
    TimeProvider timeProvider,
    ILogger<OldDataCleanupService> logger) : IOldDataCleanup
{
    /// <summary>
    /// How long deliveries stay in the log, e.g. to find out why a newsletter did not arrive. They are only needed to send
    /// each newsletter once for up to <c>Newsletter:MaxCatchUpMinutes</c>.
    /// </summary>
    public static readonly TimeSpan DeliveryRetention = TimeSpan.FromDays(90);

    /// <inheritdoc />
    public async Task RunAsync(CancellationToken cancellationToken = default)
    {
        DateTime nowUtc = timeProvider.GetUtcNow().UtcDateTime;
        int tokens = await refreshTokens.DeleteEndedSessionsAsync(nowUtc, cancellationToken);
        int deliveries = await notificationLogs.DeleteUpToAsync(nowUtc - DeliveryRetention, cancellationToken);
        logger.LogInformation("Deleted {TokenCount} tokens of ended sessions and {DeliveryCount} old deliveries.", tokens, deliveries);
    }
}

using Hangfire;
using Hermes.Application.Services.NotificationLogs;
using Hermes.Domain.ValueObjects;
using Hermes.Application.Ports.Outbound.Messaging;

namespace Hermes.Infrastructure.Adapters.Outbound.Messaging.Hangfire;

/// <summary>
/// Hangfire adapter for <see cref="INewsDigestJobService"/>: enqueues one <see cref="NotificationJobService.SendNewsDigestAsync"/> job per delivery.
/// </summary>
public sealed class NewsDigestJobWrapper(IBackgroundJobClient backgroundJobClient) : INewsDigestJobService
{
    /// <inheritdoc />
    public string? EnqueueSendNewsDigest(UserId userId, NewsletterId newsId, DateTime digestSlotStartUtc) =>
        backgroundJobClient.Enqueue<NotificationJobService>(notificationJobs =>
            notificationJobs.SendNewsDigestAsync(userId, newsId, digestSlotStartUtc, CancellationToken.None));
}

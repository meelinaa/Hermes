using Hermes.Application.Logging;
using Hermes.Application.Options.Newsletter;
using Hermes.Application.Ports.Inbound;
using Hermes.Domain.ValueObjects;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Hermes.Application.Ports.Outbound.Messaging;

namespace Hermes.Application.Services.Newsletter;

/// <summary>
/// Minutely scheduler use case: resolves due newsletter subscriptions (UTC slot wall clock) and queues one digest job per row.
/// </summary>
public sealed class NewsletterSchedulerService(
    INewsletterScheduleService newsletterScheduleService,
    INewsDigestJobService digestJobs,
    ILogger<NewsletterSchedulerService> logger,
    IOptions<NewsletterOptions> newsletterOptions) : INewsletterSchedulerRunner
{
    private readonly TimeZoneInfo _newsletterTimeZone =
        NewsletterSchedulingProvider.ResolveTimeZone(newsletterOptions.Value.TimeZoneId);

    /// <inheritdoc />
    public async Task RunAsync(CancellationToken cancellationToken = default)
    {
        using (logger.BeginScope(new Dictionary<string, object> { ["SchedulerRunId"] = Guid.NewGuid().ToString("N") }))
        {
            DateTime wallNow = NewsletterSchedulingProvider.GetWallClockNow(_newsletterTimeZone);
            DateTime slotStartWall = NewsletterSchedulingProvider.GetWallClockMinuteStart(_newsletterTimeZone);
            DateTime slotStartUtc = NewsletterSchedulingProvider.ConvertWallMinuteStartToUtc(slotStartWall, _newsletterTimeZone);

            logger.LogRunStart(_newsletterTimeZone.Id, wallNow, slotStartWall, slotStartUtc);

            DateTime slotEndUtc = slotStartUtc.AddMinutes(1);

            IReadOnlyList<(NewsletterId NewsId, UserId UserId)> due = await newsletterScheduleService
                .GetDueItemsAsync(wallNow, slotStartUtc, slotEndUtc, cancellationToken)
                .ConfigureAwait(false);

            if (due.Count > 0)
            {
                logger.LogFoundDueItems(due.Count, string.Join(", ", due.Select(d => d.NewsId.Value)));
            }

            foreach ((NewsletterId newsId, UserId userId) in due)
            {
                string? jobId = digestJobs.EnqueueSendNewsDigest(userId, newsId, slotStartUtc);
                logger.LogJobEnqueued(newsId.Value, userId.Value, jobId);
            }

            logger.LogRunEnd(slotStartUtc, due.Count);
        }
    }
}

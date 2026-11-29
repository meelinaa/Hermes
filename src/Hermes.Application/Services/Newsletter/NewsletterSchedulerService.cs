using Hermes.Application.Logging;
using Hermes.Application.Options.Newsletter;
using Hermes.Application.Ports.Inbound;
using Hermes.Application.Ports.Outbound.Messaging;
using Hermes.Application.Ports.Outbound.Persistence;
using Hermes.Domain.ValueObjects;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Hermes.Application.Services.Newsletter;

/// <summary>
/// Minutely scheduler use case: resolves due newsletter subscriptions and queues one digest job per row.
/// <list type="bullet">
/// <item>Each job is keyed by the subscription's stored slot, so re-queuing an overdue row is idempotent (slot reservation).</item>
/// <item>Missed slots within <see cref="NewsletterOptions.MaxCatchUpMinutes"/> are caught up; older ones are rescheduled without sending.</item>
/// <item>A failure for one subscription is logged and does not stop the remaining ones.</item>
/// </list>
/// </summary>
public sealed class NewsletterSchedulerService(
    INewsletterScheduleService newsletterScheduleService,
    INewsletterSchedulerStore schedulerStore,
    INewsDigestJobService digestJobs,
    ILogger<NewsletterSchedulerService> logger,
    IOptions<NewsletterOptions> newsletterOptions) : INewsletterSchedulerRunner
{
    private readonly TimeZoneInfo _newsletterTimeZone =
        NewsletterSchedulingProvider.ResolveTimeZone(newsletterOptions.Value.TimeZoneId);

    private readonly int _maxCatchUpMinutes = newsletterOptions.Value.MaxCatchUpMinutes;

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
            DateTime catchUpFromUtc = slotStartUtc.AddMinutes(-_maxCatchUpMinutes);

            IReadOnlyList<(NewsletterId NewsId, UserId UserId, DateTime SlotUtc)> due = await newsletterScheduleService
                .GetDueItemsAsync(wallNow, slotStartUtc, slotEndUtc, cancellationToken)
                .ConfigureAwait(false);

            if (due.Count > 0)
            {
                logger.LogFoundDueItems(due.Count, string.Join(", ", due.Select(d => d.NewsId.Value)));
            }

            int enqueued = 0;
            foreach ((NewsletterId newsId, UserId userId, DateTime slotUtc) in due)
            {
                cancellationToken.ThrowIfCancellationRequested();
                try
                {
                    if (slotUtc < catchUpFromUtc)
                    {
                        logger.LogSkippingStaleSlot(newsId.Value, slotUtc, _maxCatchUpMinutes);
                        // Reference one tick before the current minute so a send time in this very minute is not skipped.
                        await schedulerStore
                            .AdvanceNextDigestSlotAsync(newsId, userId, _newsletterTimeZone, slotStartUtc.AddTicks(-1), cancellationToken)
                            .ConfigureAwait(false);
                        continue;
                    }

                    if (slotUtc < slotStartUtc)
                    {
                        logger.LogCatchingUpMissedSlot(newsId.Value, slotUtc, (slotStartUtc - slotUtc).TotalMinutes);
                    }

                    string? jobId = digestJobs.EnqueueSendNewsDigest(userId, newsId, slotUtc);
                    logger.LogJobEnqueued(newsId.Value, userId.Value, jobId);
                    enqueued++;
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    logger.LogScheduleItemFailed(ex, newsId.Value, userId.Value, slotUtc);
                }
            }

            logger.LogRunEnd(slotStartUtc, enqueued);
        }
    }
}

namespace Hermes.Application.Logging;

/// <summary>
/// Log messages of the scheduler, which looks for due newsletters every minute.
/// </summary>
public static partial class SchedulerLogExtensions
{
    [LoggerMessage(EventId = 1, Level = LogLevel.Information, Message = "[NewsletterScheduler] === Run START === newsletter TZ={TzId} | minute start local={SlotLocal:o} | slotUtc={SlotUtc:o}")]
    public static partial void LogRunStart(this ILogger logger, string tzId, DateTime slotLocal, DateTime slotUtc);

    [LoggerMessage(EventId = 2, Level = LogLevel.Information, Message = "[NewsletterScheduler] Found {Count} due newsletter subscription items. Enqueuing jobs for SubscriptionIds: {SubscriptionIds}")]
    public static partial void LogFoundDueItems(this ILogger logger, int count, string subscriptionIds);

    [LoggerMessage(EventId = 3, Level = LogLevel.Debug, Message = "[NewsletterScheduler] Enqueued digest delivery newsId={NewsId} userId={UserId}, job id={JobId}.")]
    public static partial void LogJobEnqueued(this ILogger logger, int newsId, int userId, string? jobId);

    [LoggerMessage(EventId = 4, Level = LogLevel.Information, Message = "[NewsletterScheduler] === Run END === slotUtc={Slot:o} | due jobs={DueCount}")]
    public static partial void LogRunEnd(this ILogger logger, DateTime slot, int dueCount);

    [LoggerMessage(EventId = 5, Level = LogLevel.Information, Message = "Starting stale pending notification reaper cycle (threshold: {Threshold}).")]
    public static partial void LogReaperStart(this ILogger logger, TimeSpan threshold);

    [LoggerMessage(EventId = 6, Level = LogLevel.Warning, Message = "Reaped {Count} stale pending notifications.")]
    public static partial void LogReaped(this ILogger logger, int count);

    [LoggerMessage(EventId = 7, Level = LogLevel.Debug, Message = "No stale pending notifications found during reaper cycle.")]
    public static partial void LogNothingReaped(this ILogger logger);

    [LoggerMessage(EventId = 8, Level = LogLevel.Information, Message = "[NewsletterScheduler] Catching up missed slot {SlotUtc:o} for newsId={NewsId} ({LateMinutes:F0} min late).")]
    public static partial void LogCatchingUpMissedSlot(this ILogger logger, int newsId, DateTime slotUtc, double lateMinutes);

    [LoggerMessage(EventId = 9, Level = LogLevel.Warning, Message = "[NewsletterScheduler] Skipping missed slot {SlotUtc:o} for newsId={NewsId}: older than the catch-up window of {MaxCatchUpMinutes} min. Rescheduling to the next occurrence.")]
    public static partial void LogSkippingStaleSlot(this ILogger logger, int newsId, DateTime slotUtc, int maxCatchUpMinutes);

    [LoggerMessage(EventId = 10, Level = LogLevel.Error, Message = "[NewsletterScheduler] Failed to schedule newsId={NewsId} userId={UserId} for slot {SlotUtc:o}; continuing with remaining items.")]
    public static partial void LogScheduleItemFailed(this ILogger logger, Exception exception, int newsId, int userId, DateTime slotUtc);
}

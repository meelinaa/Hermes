using Microsoft.Extensions.Logging;

namespace Hermes.Application.Logging;

public static partial class SchedulerLogExtensions
{
    [LoggerMessage(EventId = 1, Level = LogLevel.Information, Message = "[NewsletterScheduler] === Run START === wall-now (newsletter TZ={TzId})={Wall:o} | minute start wall={SlotWall:o} | slotUtc={SlotUtc:o} | source=UtcNow->TZ")]
    public static partial void LogRunStart(this ILogger logger, string tzId, DateTime wall, DateTime slotWall, DateTime slotUtc);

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
}

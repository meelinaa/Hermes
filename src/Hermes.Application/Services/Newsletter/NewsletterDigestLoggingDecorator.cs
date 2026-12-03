using FluentResults;
using Hermes.Application.Observability;
using Hermes.Application.Options.Email;
using Hermes.Application.Options.Newsletter;
using Hermes.Application.Ports.Inbound;
using Hermes.Domain.Entities;
using Hermes.Domain.Enums;
using Hermes.Domain.Exceptions;
using Hermes.Domain.ValueObjects;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Hermes.Application.Ports.Outbound.Persistence;

namespace Hermes.Application.Services.Newsletter;

/// <summary>
/// Logging and idempotency decorator for newsletter digest dispatches.
/// Enforces two-phase atomic slot reservation, active lease protection, daily quota bypass, and audit persistence.
/// </summary>
public sealed class NewsletterDigestLoggingDecorator : INewsletterDigestService
{
    /// <summary>
    /// How long a delivery is protected from other jobs for the same slot. The scheduler queues overdue slots every minute
    /// until they are completed, so a delivery must always end earlier (see <see cref="MaxPreparationTime"/>). It must also
    /// be shorter than the 5 minutes after which <c>StaleNotificationReaperService</c> gives up a delivery.
    /// </summary>
    public static readonly TimeSpan ActiveLeaseGracePeriod = TimeSpan.FromMinutes(4);

    /// <summary>
    /// How long a delivery may take until its mail is transferred. The transfer itself cannot be canceled and takes up to
    /// <see cref="EmailOptions.MaxTransferTime"/>.
    /// </summary>
    public static readonly TimeSpan MaxPreparationTime = TimeSpan.FromSeconds(90);

    private readonly INewsletterDigestService _inner;
    private readonly INotificationLogRepository _notificationLogs;
    private readonly INewsletterSubscriptionStore _newsletterSubscriptions;
    private readonly INewsletterSchedulerStore _scheduler;
    private readonly IOptions<NewsletterOptions> _newsletterOptions;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger<NewsletterDigestLoggingDecorator> _logger;
    private readonly HermesMetrics _metrics;

    /// <summary>
    /// Initializes a new instance of the <see cref="NewsletterDigestLoggingDecorator"/> class.
    /// </summary>
    /// <param name="inner">The inner newsletter digest service implementation.</param>
    /// <param name="notificationLogs">The notification audit log repository.</param>
    /// <param name="newsletterSubscriptions">The newsletter subscriptions.</param>
    /// <param name="scheduler">Plans the next newsletter.</param>
    /// <param name="newsletterOptions">Configured newsletter scheduling options.</param>
    /// <param name="timeProvider">The system time provider.</param>
    /// <param name="logger">The structured logger.</param>
    /// <param name="metrics">Counts the results for dashboards and alerts.</param>
    public NewsletterDigestLoggingDecorator(
        INewsletterDigestService inner,
        INotificationLogRepository notificationLogs,
        INewsletterSubscriptionStore newsletterSubscriptions,
        INewsletterSchedulerStore scheduler,
        IOptions<NewsletterOptions> newsletterOptions,
        TimeProvider timeProvider,
        ILogger<NewsletterDigestLoggingDecorator> logger,
        HermesMetrics? metrics = null)
    {
        _inner = inner;
        _notificationLogs = notificationLogs;
        _newsletterSubscriptions = newsletterSubscriptions;
        _scheduler = scheduler;
        _newsletterOptions = newsletterOptions;
        _timeProvider = timeProvider;
        _logger = logger;
        _metrics = metrics ?? HermesMetrics.Shared;
    }

    /// <summary>
    /// Executes the two-phase digest dispatch: atomically reserves the target slot, transmits the email via inner service, and finalizes audit log status.
    /// </summary>
    /// <param name="userId">The recipient user ID.</param>
    /// <param name="newsId">The newsletter subscription ID.</param>
    /// <param name="digestSlotStartUtc">The UTC schedule slot timestamp.</param>
    /// <param name="cancellationToken">Cancellation token for async operations.</param>
    /// <returns>A Result indicating true if sent, or false if skipped.</returns>
    public async Task<Result<bool>> SendAsync(UserId userId, NewsletterId newsId, DateTime digestSlotStartUtc, CancellationToken cancellationToken = default)
    {
        // Deleted since the job was queued, maybe together with the user. There is nothing left to send or log.
        if (await _newsletterSubscriptions.GetNewsByIdAsync(userId, newsId, cancellationToken) is null)
        {
            _logger.LogInformation("Newsletter subscription {NewsId} of user {UserId} no longer exists. Skipping.", newsId.Value, userId.Value);
            return Result.Ok(false);
        }

        DateTime slot = NewsletterSlot.Containing(digestSlotStartUtc);

        DateTime nowUtc = _timeProvider.GetUtcNow().UtcDateTime;
        var proposedLog = NotificationLog.Create(userId, DeliveryChannel.Email, slot, newsId, nowUtc);

        SlotReservationResult reservation = await _notificationLogs
            .TryReserveSlotAsync(proposedLog, ActiveLeaseGracePeriod, cancellationToken);

        if (!reservation.IsAcquired)
        {
            _logger.LogInformation(
                "Slot {Slot} for user {UserId} and news {NewsId} is not acquired (Status: {Status}). Skipping duplicate/in-flight dispatch.",
                slot,
                userId.Value,
                newsId.Value,
                reservation.Status);

            await AdvanceNextDigestSlotAsync(newsId, userId, slot, cancellationToken);
            return Result.Ok(false);
        }

        NotificationLog activeLog = reservation.Log;
        long start = _timeProvider.GetTimestamp();

        Result<bool> result;
        try
        {
            result = await SendWithTimeLimitAsync(userId, newsId, digestSlotStartUtc, cancellationToken);
        }
        catch (DailyQuotaExceededException ex)
        {
            // Terminal non-transient condition: Do NOT retry in Hangfire today
            _logger.LogCritical(
                ex,
                "Terminal news provider quota exceeded for user {UserId} and news {NewsId}. Halting job execution for today.",
                userId.Value,
                newsId.Value);

            await SaveFailureAsync(ex.Message);
            return Result.Fail(ex.Message);
        }
        catch (OperationCanceledException)
        {
            _logger.LogWarning("Newsletter digest operation was canceled for user {UserId} and news {NewsId}.", userId.Value, newsId.Value);
            await SaveFailureAsync("Operation canceled");
            throw;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Exception occurred during newsletter digest for user {UserId} and news {NewsId}.", userId.Value, newsId.Value);
            await SaveFailureAsync(ex.Message);
            throw;
        }

        if (result.IsFailed)
        {
            string error = result.Errors[0].Message;
            _logger.LogError("Newsletter digest failed for user {UserId} and news {NewsId}: {Error}", userId.Value, newsId.Value, error);
            await SaveFailureAsync(error);
            return result;
        }

        if (result.Value)
            activeLog.MarkAsSent(_timeProvider.GetUtcNow().UtcDateTime);
        else
            activeLog.MarkAsSkipped();

        _metrics.RecordNewsletter(result.Value ? HermesMetrics.SENT : HermesMetrics.SKIPPED, _timeProvider.GetElapsedTime(start));
        await SaveAsync();
        return result;

        Task SaveFailureAsync(string error)
        {
            _metrics.RecordNewsletter(HermesMetrics.FAILED, _timeProvider.GetElapsedTime(start));
            activeLog.MarkAsFailed(error, null);
            return SaveAsync();
        }

        // The mail may already have been sent. So the result is also saved when the worker stops, and a problem with saving
        // must not mark the newsletter as failed. Otherwise, the next attempt would send it again.
        async Task SaveAsync()
        {
            try
            {
                await _notificationLogs.UpdateNotificationLogAsync(activeLog, CancellationToken.None);
            }
            finally
            {
                await AdvanceNextDigestSlotAsync(newsId, userId, slot, CancellationToken.None);
            }
        }
    }

    /// <summary>
    /// Cancels the delivery if it takes too long, so it has ended before another job may start it again.
    /// </summary>
    /// <exception cref="TimeoutException">The mail could not be transferred in time.</exception>
    private async Task<Result<bool>> SendWithTimeLimitAsync(
        UserId userId, NewsletterId newsId, DateTime digestSlotStartUtc, CancellationToken cancellationToken)
    {
        using CancellationTokenSource timeLimit = new(MaxPreparationTime, _timeProvider);
        using CancellationTokenSource stop = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, timeLimit.Token);
        try
        {
            return await _inner.SendAsync(userId, newsId, digestSlotStartUtc, stop.Token);
        }
        catch (OperationCanceledException exception) when (!cancellationToken.IsCancellationRequested && timeLimit.IsCancellationRequested)
        {
            throw new TimeoutException($"The newsletter could not be sent within {MaxPreparationTime.TotalSeconds} seconds.", exception);
        }
    }

    /// <summary>
    /// Continues with the next slot that is still due. A slot in the current minute must not be skipped. Older ones are
    /// skipped, so several missed slots cause only one mail.
    /// </summary>
    /// <param name="newsId">The subscription.</param>
    /// <param name="userId">The owner of the subscription.</param>
    /// <param name="slot">The slot that was just handled.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    private ValueTask AdvanceNextDigestSlotAsync(NewsletterId newsId, UserId userId, DateTime slot, CancellationToken cancellationToken)
    {
        DateTime beforeCurrentSlot = NewsletterSlot.Containing(_timeProvider.GetUtcNow().UtcDateTime).AddTicks(-1);
        DateTime reference = slot > beforeCurrentSlot ? slot : beforeCurrentSlot;
        return _scheduler.AdvanceNextDigestSlotAsync(
            newsId, userId, _newsletterOptions.Value.GetTimeZone(), reference, cancellationToken);
    }
}

using Hangfire;
using Hermes.Application.Options.Newsletter;
using Hermes.Application.Ports.Inbound;
using Hermes.Application.Services.Newsletter;
using Microsoft.Extensions.Options;

namespace Hermes.Worker.Hosting;

/// <summary>
/// Registers the recurring Hangfire jobs of the worker.
/// </summary>
public static class RecurringJobHostExtensions
{
    /// <summary>
    /// The ID of the job that checks every minute which newsletters are due.
    /// </summary>
    public const string NEWSLETTER_SCHEDULER_ID = "newsletter-scheduler";

    /// <summary>
    /// The ID in older versions, although the job already ran every minute.
    /// </summary>
    private const string FORMER_NEWSLETTER_SCHEDULER_ID = "newsletter-scheduler-hourly";

    /// <summary>
    /// Adds all recurring jobs to the worker's job storage or updates them.
    /// </summary>
    /// <param name="host">The worker host.</param>
    public static void AddHermesRecurringJobs(this IHost host)
    {
        IRecurringJobManager recurringJobs = host.Services.GetRequiredService<IRecurringJobManager>();
        TimeZoneInfo timeZone = host.Services.GetRequiredService<IOptions<NewsletterOptions>>().Value.GetTimeZone();

        // Otherwise, both jobs would run in existing databases.
        recurringJobs.RemoveIfExists(FORMER_NEWSLETTER_SCHEDULER_ID);
        recurringJobs.AddOrUpdate<INewsletterSchedulerRunner>(
            NEWSLETTER_SCHEDULER_ID,
            scheduler => scheduler.RunAsync(CancellationToken.None),
            Cron.Minutely(),
            new RecurringJobOptions { TimeZone = timeZone });

        recurringJobs.AddOrUpdate<IOutboxMessageProcessor>(
            "outbox-message-processor",
            processor => processor.ProcessPendingMessagesAsync(50, CancellationToken.None),
            Cron.Minutely());

        recurringJobs.AddOrUpdate<IOutboxMessageProcessor>(
            "outbox-cleanup",
            processor => processor.DeleteFinishedMessagesAsync(CancellationToken.None),
            Cron.Hourly());

        recurringJobs.AddOrUpdate<IStaleNotificationReaper>(
            "stale-notification-reaper",
            reaper => reaper.RunAsync(CancellationToken.None),
            "*/5 * * * *");

        recurringJobs.AddOrUpdate<IVerificationMailCleanup>(
            "verification-mail-cleanup",
            cleanup => cleanup.RunAsync(CancellationToken.None),
            Cron.Hourly());

        recurringJobs.AddOrUpdate<IOldDataCleanup>(
            "old-data-cleanup",
            cleanup => cleanup.RunAsync(CancellationToken.None),
            Cron.Daily(3));
    }
}

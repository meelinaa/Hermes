using Hangfire;
using Hermes.Application.Constants;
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
    /// Adds all recurring jobs to the worker's job storage or updates them. They target inbound ports of the application
    /// layer, so any host that references Hermes.Application can load them, e.g. the API when it triggers a scheduler run.
    /// </summary>
    /// <param name="host">The worker host.</param>
    public static void AddHermesRecurringJobs(this IHost host)
    {
        IRecurringJobManager recurringJobs = host.Services.GetRequiredService<IRecurringJobManager>();
        string timeZoneId = host.Services.GetRequiredService<IOptions<NewsletterOptions>>().Value.TimeZoneId;

        recurringJobs.AddOrUpdate<INewsletterSchedulerRunner>(
            RecurringJobConstants.ID,
            scheduler => scheduler.RunAsync(CancellationToken.None),
            Cron.Minutely(),
            new RecurringJobOptions { TimeZone = NewsletterSchedulingProvider.ResolveTimeZone(timeZoneId) });

        recurringJobs.AddOrUpdate<IOutboxMessageProcessor>(
            "outbox-message-processor",
            processor => processor.ProcessPendingMessagesAsync(50, CancellationToken.None),
            Cron.Minutely());

        recurringJobs.AddOrUpdate<IStaleNotificationReaper>(
            "stale-notification-reaper",
            reaper => reaper.RunAsync(CancellationToken.None),
            "*/5 * * * *");

        recurringJobs.AddOrUpdate<IVerificationMailCleanup>(
            "verification-mail-cleanup",
            cleanup => cleanup.RunAsync(CancellationToken.None),
            Cron.Hourly());
    }
}

using Hangfire;
using Serilog;

using Hermes.Application.Constants;
using Hermes.Application.Options.Newsletter;
using Hermes.Application.Ports.Inbound;
using Hermes.Application.Services.Newsletter;
using Hermes.Worker.Hosting;

WorkerSerilogBootstrapService.InitializeBootstrapLogger();

try
{
    HostApplicationBuilder builder = Host.CreateApplicationBuilder(args);

    builder.UseHermesWorkerSerilog();
    builder.AddHermesWorkerOpenTelemetry();

    builder.AddHermesWorker();

    var newsletterOpts = new NewsletterOptions();
    builder.Configuration.GetSection(NewsletterOptions.SECTION_NAME).Bind(newsletterOpts);
    TimeZoneInfo hangfireNewsletterTz = NewsletterSchedulingProvider.ResolveTimeZone(newsletterOpts.TimeZoneId);

    IHost host = builder.Build();

    using (IServiceScope scope = host.Services.CreateScope())
    {
        JobStorage? storage = scope.ServiceProvider.GetService<JobStorage>();
        if (storage is not null)
            JobStorage.Current = storage;
    }

    host.LogSmtpDevHints();

    // Recurring jobs target Application inbound ports, so any host referencing Hermes.Application
    // (e.g. the API triggering an immediate scheduler run) can deserialize the stored job.
    RecurringJob.AddOrUpdate<INewsletterSchedulerRunner>(
        RecurringJobConstants.ID,
        scheduler => scheduler.RunAsync(CancellationToken.None),
        Cron.Minutely(),
        new RecurringJobOptions { TimeZone = hangfireNewsletterTz });

    RecurringJob.AddOrUpdate<IOutboxMessageProcessor>(
        "outbox-message-processor",
        processor => processor.ProcessPendingMessagesAsync(50, CancellationToken.None),
        Cron.Minutely());

    RecurringJob.AddOrUpdate<IStaleNotificationReaper>(
        "stale-notification-reaper",
        reaper => reaper.RunAsync(CancellationToken.None),
        "*/5 * * * *");

    RecurringJob.AddOrUpdate<IVerificationMailCleanup>(
        "verification-mail-cleanup",
        cleanup => cleanup.RunAsync(CancellationToken.None),
        Cron.Hourly());

    host.Run();
}
catch (Exception ex)
{
    Log.Fatal(ex, "Hermes.Worker terminated unexpectedly");
    throw;
}
finally
{
    Log.CloseAndFlush();
}

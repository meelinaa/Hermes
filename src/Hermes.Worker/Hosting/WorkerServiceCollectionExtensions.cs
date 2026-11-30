using Hangfire;
using Hangfire.MySql;
using Polly;
using Polly.Retry;
using StackExchange.Redis;

using Hermes.Application;
using Hermes.Application.Options.Email;
using Hermes.Application.Options.External;
using Hermes.Application.Options.Newsletter;
using Hermes.Application.Ports.Outbound.Notifications;
using Hermes.Application.Services.Newsletter;
using Hermes.Application.Services.NotificationLogs;
using Hermes.Infrastructure;
using Hermes.Infrastructure.Adapters.Outbound.Messaging.Hangfire;
using Hermes.Infrastructure.Adapters.Outbound.RateLimiting;
using Hermes.Infrastructure.Adapters.Outbound.Security;
using Hermes.Notifications;
using Hermes.Notifications.Adapters.Outbound.Email;
using Hermes.Worker.Filters.Hangfire;
using Hermes.Worker.Logging;

namespace Hermes.Worker.Hosting;

/// <summary>
/// Composition root of the background worker: wires adapter modules, background use cases, configuration,
/// Redis-backed rate limiting, and the Hangfire server.
/// </summary>
public static class WorkerServiceCollectionExtensions
{
    public static void AddHermesWorker(this HostApplicationBuilder builder)
    {
        string connectionString = builder.Configuration.GetConnectionString("DefaultConnection")
            ?? builder.Configuration["CONNECTION_STRING"]
            ?? throw new InvalidOperationException("Configure ConnectionStrings:DefaultConnection or CONNECTION_STRING.");

        string? hangfireConnectionRaw = builder.Configuration.GetConnectionString("Hangfire");
        string hangfireConnection = string.IsNullOrWhiteSpace(hangfireConnectionRaw)
            ? connectionString
            : hangfireConnectionRaw;

        string? redisConnectionString = builder.Configuration.GetConnectionString("Redis");
        if (string.IsNullOrWhiteSpace(redisConnectionString))
            throw new InvalidOperationException("Configure ConnectionStrings:Redis.");

        builder.Services.AddHermesRedis(redisConnectionString);

        // Configuration
        builder.Services.AddOptions<EmailOptions>().BindConfiguration(EmailOptions.SECTION_NAME).ValidateDataAnnotations().ValidateOnStart();
        builder.Services.AddHermesNewsApiOptions().ValidateDataAnnotations().ValidateOnStart();
        builder.Services.AddOptions<HermesSiteUrlsOptions>().BindConfiguration(HermesSiteUrlsOptions.SECTION_NAME).ValidateDataAnnotations().ValidateOnStart();
        builder.Services.AddOptions<NewsletterOptions>().BindConfiguration(NewsletterOptions.SECTION_NAME).ValidateDataAnnotations().ValidateOnStart();
        builder.Services.AddOptions<UnsubscribeOptions>()
            .BindConfiguration(UnsubscribeOptions.SECTION_NAME)
            .ValidateDataAnnotations()
            .RejectPublishedSigningKey($"{UnsubscribeOptions.SECTION_NAME}:{nameof(UnsubscribeOptions.SigningKey)}", options => options.SigningKey)
            .ValidateOnStart();

        // Outbound adapters (driven side)
        builder.Services.AddHermesPersistence(connectionString);
        builder.Services.AddHermesSecurityAdapters();
        builder.Services.AddHermesHangfireJobAdapters();
        builder.Services.AddHermesNotifications();

        // The time limit applies to all attempts together. Each attempt counts towards the rate limit.
        builder.Services.AddResiliencePipeline(SmtpEmailClient.PIPELINE_NAME, (pipeline, context) => pipeline
            .AddTimeout(TimeSpan.FromMinutes(1))
            .AddRetry(new RetryStrategyOptions
            {
                ShouldHandle = new PredicateBuilder().Handle<Exception>(SmtpErrors.IsTemporary),
                MaxRetryAttempts = 3,
                Delay = TimeSpan.FromSeconds(context.ServiceProvider.GetRequiredService<EmailOptions>().RetryDelaySeconds),
                BackoffType = DelayBackoffType.Exponential,
            })
            .AddRateLimiter(CreateRateLimiter(context.ServiceProvider, "smtp_global_ratelimit")));

        builder.Services.AddHermesNewsApiClient(services => CreateRateLimiter(services, "newsapi_global_ratelimit"));

        // Use cases (inbound ports) driven by Hangfire jobs
        builder.Services.AddHermesBackgroundUseCases();

        // Hangfire server
        builder.Services.AddHangfire(configuration => configuration
            .UseSimpleAssemblyNameTypeSerializer()
            .UseRecommendedSerializerSettings()
            .UseStorage(CreateJobStorage(hangfireConnection))
            .UseFilter(new AutomaticRetryAttribute
            {
                Attempts = 3,
                OnAttemptsExceeded = AttemptsExceededAction.Fail,
                ExceptOn = [typeof(PermanentJobFailureException), typeof(EmailRejectedException)],
            })
            .UseFilter(new NewsletterQueueFilter())
            .UseFilter(new CorrelationIdServerFilter())
            .UseFilter(new HangfireTraceContextServerFilter()));

        // Only one of the servers has to run the schedulers.
        builder.Services.AddHangfireServer(options => options.WorkerCount = 5);
        builder.Services.AddHangfireServer(options =>
        {
            options.Queues = [NewsletterQueueFilter.QUEUE_NAME];
            options.WorkerCount = 10;
            options.IsLightweightServer = true;
        });
    }

    private static MySqlStorage CreateJobStorage(string connectionString)
    {
        MySqlStorage storage = new(connectionString, new MySqlStorageOptions
        {
            TablesPrefix = "Hangfire",

            // The storage does not tell the worker about new jobs, so each thread checks for them regularly. With the
            // default of 15 seconds, verification mails would often be late.
            QueuePollInterval = TimeSpan.FromSeconds(2),

            // If the worker crashes, its jobs start again this long after their start. With the default of 30 minutes, mails
            // would be very late. By then, the newsletter must no longer be reserved. Otherwise, its job would skip it, and
            // nothing else would send it. Sending a mail always ends earlier, so it never runs twice at the same time.
            // The library says that this option is obsolete because jobs start again immediately. They do not, and its
            // MySqlJobQueue still uses this value.
#pragma warning disable CS0618
            InvisibilityTimeout = NewsletterDigestLoggingDecorator.ActiveLeaseGracePeriod + TimeSpan.FromMinutes(1),
#pragma warning restore CS0618
        });
        HangfireScoreColumn.UseDouble(connectionString);
        return storage;
    }

    /// <summary>
    /// Creates a limiter for five calls per second in total across all workers.
    /// </summary>
    private static RedisRateLimiter CreateRateLimiter(IServiceProvider services, string key) =>
        new(services.GetRequiredService<IConnectionMultiplexer>(),
            key,
            limit: 5,
            window: TimeSpan.FromSeconds(1),
            services.GetRequiredService<ILogger<RedisRateLimiter>>());

    /// <summary>
    /// Logs the settings for the mail server on startup, so mistakes are easy to find.
    /// </summary>
    public static void LogSmtpDevHints(this IHost host)
    {
        ILogger logger = host.Services.GetRequiredService<ILoggerFactory>().CreateLogger("Hermes.Worker");
        EmailOptions smtp = host.Services.GetRequiredService<EmailOptions>();
        logger.LogSmtpInfo(smtp.Host, smtp.Port, smtp.EnableSsl, smtp.DefaultFromAddress);
        if (!smtp.EnableSsl && !string.IsNullOrWhiteSpace(smtp.Username))
            logger.LogSmtpWithoutEncryption();
    }
}

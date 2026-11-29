using System.Net.Mail;
using Hangfire;
using Hangfire.MySql;
using Polly;
using Polly.Retry;
using StackExchange.Redis;

using Hermes.Application;
using Hermes.Application.Options.Auth;
using Hermes.Application.Options.Email;
using Hermes.Application.Options.External;
using Hermes.Application.Options.Newsletter;
using Hermes.Application.Services.NotificationLogs;
using Hermes.Infrastructure;
using Hermes.Infrastructure.Adapters.Outbound.RateLimiting;
using Hermes.Infrastructure.Adapters.Outbound.Security;
using Hermes.Notifications;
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

        IConnectionMultiplexer redis = ConnectionMultiplexer.Connect(redisConnectionString);
        builder.Services.AddSingleton(redis);

        // Configuration
        builder.Services.AddOptions<EmailOptions>().BindConfiguration(EmailOptions.SECTION_NAME).ValidateDataAnnotations().ValidateOnStart();
        builder.Services.AddHermesNewsApiOptions().ValidateDataAnnotations().ValidateOnStart();
        builder.Services.AddOptions<HttpResilienceOptions>().BindConfiguration(HttpResilienceOptions.SECTION_NAME);
        builder.Services.AddOptions<HermesSiteUrlsOptions>().BindConfiguration(HermesSiteUrlsOptions.SECTION_NAME).ValidateDataAnnotations().ValidateOnStart();
        builder.Services.AddOptions<NewsletterOptions>().BindConfiguration(NewsletterOptions.SECTION_NAME).ValidateDataAnnotations().ValidateOnStart();
        builder.Services.AddOptions<UnsubscribeOptions>()
            .BindConfiguration(UnsubscribeOptions.SECTION_NAME)
            .ValidateDataAnnotations()
            .RejectPublishedSigningKey($"{UnsubscribeOptions.SECTION_NAME}:{nameof(UnsubscribeOptions.SigningKey)}", options => options.SigningKey)
            .ValidateOnStart();
        builder.Services.AddOptions<SecurityOptions>().BindConfiguration(SecurityOptions.SECTION_NAME).ValidateDataAnnotations().ValidateOnStart();

        // Outbound adapters (driven side)
        builder.Services.AddHermesPersistence(connectionString);
        builder.Services.AddHermesSecurityAdapters();
        builder.Services.AddHermesHangfireJobAdapters();
        builder.Services.AddHermesNotifications();

        builder.Services.AddResiliencePipeline("smtp-retry", pipelineBuilder =>
        {
            // Dropping requests if they exceed 5 emails per second across all workers.
            pipelineBuilder.AddRateLimiter(new RedisRateLimiter(redis, "smtp_global_ratelimit", limit: 5, window: TimeSpan.FromSeconds(1)));

            pipelineBuilder.AddRetry(new RetryStrategyOptions
            {
                ShouldHandle = new PredicateBuilder().Handle<SmtpException>().Handle<IOException>(),
                MaxRetryAttempts = 3,
                Delay = TimeSpan.FromSeconds(2),
                BackoffType = DelayBackoffType.Exponential
            });
        });

        var resilienceOptions = builder.Configuration.GetSection(HttpResilienceOptions.SECTION_NAME).Get<HttpResilienceOptions>() ?? new HttpResilienceOptions();
        RedisRateLimiter newsApiLimiter = new(redis, "newsapi_global_ratelimit", limit: 5, window: TimeSpan.FromSeconds(1));
        builder.Services.AddHermesNewsApiClient(resilienceOptions, newsApiLimiter);

        // Use cases (inbound ports) driven by Hangfire jobs
        builder.Services.AddHermesBackgroundUseCases();

        // Hangfire server
        builder.Services.AddHangfire(configuration => configuration
            .UseSimpleAssemblyNameTypeSerializer()
            .UseRecommendedSerializerSettings()
            .UseStorage(new MySqlStorage(hangfireConnection, new MySqlStorageOptions
            {
                TablesPrefix = "Hangfire"
            }))
            .UseFilter(new AutomaticRetryAttribute
            {
                Attempts = 3,
                OnAttemptsExceeded = AttemptsExceededAction.Fail,
                ExceptOn = [typeof(PermanentJobFailureException)],
            })
            .UseFilter(new CorrelationIdServerFilter())
            .UseFilter(new HangfireTraceContextServerFilter()));

        builder.Services.AddHangfireServer();
    }

    /// <summary>Logs SMTP connection details on startup for developer visibility.</summary>
    public static void LogSmtpDevHints(this IHost host)
    {
        ILogger logger = host.Services.GetRequiredService<ILoggerFactory>().CreateLogger("Hermes.Worker");
        EmailOptions smtp = host.Services.GetRequiredService<EmailOptions>();
        logger.LogSmtpInfo(smtp.Host, smtp.Port, smtp.EnableSsl, smtp.DefaultFromAddress);
    }
}

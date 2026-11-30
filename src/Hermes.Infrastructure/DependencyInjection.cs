using System.Threading.RateLimiting;
using Hermes.Application.Options.External;
using Hermes.Application.Ports.Outbound.External;
using Hermes.Application.Ports.Outbound.Messaging;
using Hermes.Application.Ports.Outbound.Persistence;
using Hermes.Application.Ports.Outbound.Security;
using Hermes.Infrastructure.Adapters.Outbound.External.Demo;
using Hermes.Infrastructure.Adapters.Outbound.External.NewsApi.Client;
using Hermes.Infrastructure.Adapters.Outbound.Messaging;
using Hermes.Infrastructure.Adapters.Outbound.Messaging.Hangfire;
using Hermes.Infrastructure.Adapters.Outbound.Persistence.Dapper;
using Hermes.Infrastructure.Adapters.Outbound.Persistence.Data;
using Hermes.Infrastructure.Adapters.Outbound.Persistence.Outbox;
using Hermes.Infrastructure.Adapters.Outbound.Persistence.Repositories;
using Hermes.Infrastructure.Adapters.Outbound.Security;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Http.Resilience;
using Microsoft.Extensions.Options;
using Polly;
using StackExchange.Redis;

namespace Hermes.Infrastructure;

/// <summary>
/// Registers the infrastructure adapters that implement the application's outbound ports.
/// Hosts call these modules instead of wiring concrete adapter types themselves.
/// </summary>
public static class DependencyInjection
{
    /// <summary>
    /// Registers MySQL persistence: EF Core <see cref="HermesDbContext"/>, Dapper read queries, repositories (one instance
    /// per scope exposed through all of its store interfaces), the transactional outbox, and the domain event dispatcher.
    /// </summary>
    /// <param name="services">The service collection.</param>
    /// <param name="connectionString">The MySQL connection string.</param>
    /// <param name="serverVersion">
    /// A pinned server version. When <see langword="null"/>, the version is auto-detected (opens a connection at registration time).
    /// </param>
    /// <returns>The same service collection for chaining.</returns>
    public static IServiceCollection AddHermesPersistence(this IServiceCollection services, string connectionString, ServerVersion? serverVersion = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(connectionString);
        ServerVersion version = serverVersion ?? ServerVersion.AutoDetect(connectionString);

        services.AddDbContext<HermesDbContext>(options => options.UseMySql(connectionString, version));

        services.TryAddSingleton<ISqlConnectionFactory>(new MySqlConnectionFactory(connectionString));
        services.TryAddScoped<IUserReadQueries, UserDapperQueries>();
        services.TryAddScoped<INewsletterReadQueries, NewsletterDapperQueries>();

        services.TryAddScoped<UserRepository>();
        services.TryAddScoped<IUserRepository>(sp => sp.GetRequiredService<UserRepository>());
        services.TryAddScoped<IUserStore>(sp => sp.GetRequiredService<UserRepository>());
        services.TryAddScoped<IUserAuthStore>(sp => sp.GetRequiredService<UserRepository>());
        services.TryAddScoped<IUserVerificationStore>(sp => sp.GetRequiredService<UserRepository>());

        services.TryAddScoped<NewsletterSubscriptionRepository>();
        services.TryAddScoped<INewsletterSubscriptionRepository>(sp => sp.GetRequiredService<NewsletterSubscriptionRepository>());
        services.TryAddScoped<INewsletterSubscriptionStore>(sp => sp.GetRequiredService<NewsletterSubscriptionRepository>());
        services.TryAddScoped<INewsletterSchedulerStore>(sp => sp.GetRequiredService<NewsletterSubscriptionRepository>());

        services.TryAddScoped<IRefreshTokenRepository, RefreshTokenRepository>();
        services.TryAddScoped<INotificationLogRepository, NotificationLogRepository>();
        services.TryAddScoped<INewsApiUsageStore, NewsApiUsageRepository>();

        services.TryAddScoped<IOutboxStore, EfOutboxStore>();
        services.TryAddSingleton<IDomainEventSerializer, JsonDomainEventSerializer>();
        services.TryAddScoped<IDomainEventDispatcher, DomainEventDispatcher>();

        return services;
    }

    /// <summary>
    /// Registers security adapters: BCrypt password hashing, hashing of verification codes, JWT access token issuing, and
    /// signed unsubscribe tokens.
    /// Requires <c>JwtOptions</c> (only where access tokens are issued) and <c>UnsubscribeOptions</c> to be bound by the host.
    /// </summary>
    /// <param name="services">The service collection.</param>
    /// <returns>The same service collection for chaining.</returns>
    public static IServiceCollection AddHermesSecurityAdapters(this IServiceCollection services)
    {
        services.TryAddSingleton<IPasswordHasher, BCryptPasswordHasher>();
        services.TryAddSingleton<IJwtTokenProvider, JwtTokenProvider>();
        services.TryAddSingleton<IUnsubscribeTokenProvider, HmacUnsubscribeTokenProvider>();
        services.TryAddSingleton<IVerificationCodeHasher, HmacVerificationCodeHasher>();
        return services;
    }

    /// <summary>
    /// Registers the Hangfire adapters for the background job ports (verification mail, digest delivery).
    /// Requires Hangfire itself (<c>JobStorage</c>, <c>IBackgroundJobClient</c>) to be configured by the host.
    /// </summary>
    /// <param name="services">The service collection.</param>
    /// <returns>The same service collection for chaining.</returns>
    public static IServiceCollection AddHermesHangfireJobAdapters(this IServiceCollection services)
    {
        services.TryAddSingleton<IVerificationMailJobService, VerificationMailJobWrapper>();
        services.TryAddSingleton<INewsDigestJobService, NewsDigestJobWrapper>();
        return services;
    }

    /// <summary>
    /// Registers the connection to Redis. If Redis is not available, commands fail immediately, and the connection is
    /// restored in the background.
    /// </summary>
    /// <param name="services">The service collection.</param>
    /// <param name="connectionString">The address of Redis and optional settings.</param>
    /// <returns>The same service collection for chaining.</returns>
    public static IServiceCollection AddHermesRedis(this IServiceCollection services, string connectionString)
    {
        ConfigurationOptions options = ConfigurationOptions.Parse(connectionString);
        options.AbortOnConnectFail = false;
        options.BacklogPolicy = BacklogPolicy.FailFast;

        services.TryAddSingleton<IConnectionMultiplexer>(_ => ConnectionMultiplexer.Connect(options));
        return services;
    }

    /// <summary>
    /// Registers the settings for the news API. Values from the former section are only used if the new one does not contain
    /// them.
    /// </summary>
    /// <param name="services">The service collection.</param>
    /// <returns>The options builder, e.g. to validate the settings on startup.</returns>
    public static OptionsBuilder<NewsApiOptions> AddHermesNewsApiOptions(this IServiceCollection services) =>
        services.AddOptions<NewsApiOptions>()
            .BindConfiguration(NewsApiOptions.FORMER_SECTION_NAME)
            .BindConfiguration(NewsApiOptions.SECTION_NAME);

    /// <summary>
    /// Registers the NewsAPI client with the standard HTTP resilience pipeline, and the cache for live searches. In demo
    /// mode (<see cref="NewsApiOptions.DemoMode"/>), <see cref="INewsArticleProvider"/> makes up articles instead of using
    /// the client, and the host logs a warning at startup. Requires <see cref="AddHermesNewsApiOptions"/>. The host does not
    /// start if the settings in <see cref="HttpResilienceOptions"/> are invalid or do not fit together.
    /// </summary>
    /// <param name="services">The service collection.</param>
    /// <param name="createRateLimiter">
    /// Creates a limiter for all searches, or null for none. Retries do not count, because waiting for the limiter would
    /// then count as a slow response of the news API.
    /// </param>
    /// <returns>The HTTP client builder for further customization.</returns>
    public static IHttpClientBuilder AddHermesNewsApiClient(
        this IServiceCollection services,
        Func<IServiceProvider, RateLimiter>? createRateLimiter = null)
    {
        services.AddMemoryCache();
        services.TryAddSingleton<INewsPreviewCache, MemoryNewsPreviewCache>();
        services.AddHostedService<DemoModeStartupWarning>();
        services.TryAddTransient<INewsArticleProvider>(sp => sp.GetRequiredService<IOptions<NewsApiOptions>>().Value.DemoMode
            ? new DemoNewsArticleProvider()
            : sp.GetRequiredService<NewsApiClient>());

        services.AddOptions<HttpResilienceOptions>().BindConfiguration(HttpResilienceOptions.SECTION_NAME).ValidateDataAnnotations();
        IHttpClientBuilder builder = services.AddHttpClient<NewsApiClient>();
        string pipelineName = builder.AddStandardResilienceHandler().Configure((options, serviceProvider) =>
        {
            HttpResilienceOptions resilience = serviceProvider.GetRequiredService<IOptions<HttpResilienceOptions>>().Value;
            options.Retry.MaxRetryAttempts = resilience.MaxRetryAttempts;
            options.Retry.Delay = TimeSpan.FromMilliseconds(resilience.BaseDelayMilliseconds);
            options.Retry.BackoffType = DelayBackoffType.Exponential;
            options.AttemptTimeout.Timeout = TimeSpan.FromSeconds(resilience.AttemptTimeoutSeconds);
            options.TotalRequestTimeout.Timeout = TimeSpan.FromSeconds(resilience.TotalRequestTimeoutSeconds);
            options.CircuitBreaker.SamplingDuration = TimeSpan.FromSeconds(resilience.CircuitBreakerSamplingDurationSeconds);
            options.CircuitBreaker.FailureRatio = resilience.CircuitBreakerFailureRatio;
            options.CircuitBreaker.MinimumThroughput = resilience.CircuitBreakerMinimumThroughput;
            if (createRateLimiter is not null)
            {
                // Checking the settings on startup must not wait for Redis.
                Lazy<RateLimiter> rateLimiter = new(() => createRateLimiter(serviceProvider));
                options.RateLimiter.RateLimiter = args => rateLimiter.Value.AcquireAsync(1, args.Context.CancellationToken);
            }
        }).PipelineName;
        services.AddOptions<HttpStandardResilienceOptions>(pipelineName).ValidateOnStart();

        return builder;
    }
}

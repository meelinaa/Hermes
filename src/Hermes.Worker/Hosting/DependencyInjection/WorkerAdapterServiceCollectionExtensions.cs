namespace Hermes.Worker.Hosting.DependencyInjection;

/// <summary>
/// Adds the adapters of <c>Hermes.Infrastructure</c> that the use cases of the worker need.
/// </summary>
public static class WorkerAdapterServiceCollectionExtensions
{
    /// <summary>
    /// Adds the database, Redis, security (e.g. for links to unsubscribe), new jobs, and the news API.
    /// </summary>
    /// <param name="services">The service collection.</param>
    /// <param name="configuration">The settings of the worker.</param>
    /// <returns>The same service collection for chaining.</returns>
    public static IServiceCollection AddHermesWorkerAdapters(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddHermesPersistence(configuration.GetDatabaseConnectionString());
        services.AddHermesRedis(configuration.GetRedisConnectionString());
        services.AddHermesSecurityAdapters();
        services.AddHermesHangfireJobAdapters();
        services.AddHermesNewsApiClient(provider => SharedRateLimiterFactory.Create(provider, "newsapi_global_ratelimit"));
        return services;
    }
}

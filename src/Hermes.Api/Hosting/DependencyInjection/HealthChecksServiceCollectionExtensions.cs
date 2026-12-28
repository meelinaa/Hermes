namespace Hermes.Api.Hosting.DependencyInjection;

/// <summary>
/// Adds the health checks.
/// </summary>
public static class HealthChecksServiceCollectionExtensions
{
    /// <summary>
    /// Checks whether the API reaches the database.
    /// </summary>
    /// <param name="services">The service collection.</param>
    /// <returns>The same service collection for chaining.</returns>
    public static IServiceCollection AddHermesHealthChecks(this IServiceCollection services)
    {
        services.AddHealthChecks()
            .AddDbContextCheck<HermesDbContext>("database", failureStatus: HealthStatus.Unhealthy, tags: [HealthCheckConstants.READY_TAG]);

        return services;
    }
}

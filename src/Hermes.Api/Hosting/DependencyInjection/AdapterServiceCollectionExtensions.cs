namespace Hermes.Api.Hosting.DependencyInjection;

/// <summary>
/// Adds the adapters of <c>Hermes.Infrastructure</c> that the use cases of the API need.
/// </summary>
public static class AdapterServiceCollectionExtensions
{
    /// <summary>
    /// Adds the database, security (e.g. passwords and tokens), the jobs for the worker, and the news API.
    /// </summary>
    /// <param name="services">The service collection.</param>
    /// <param name="configuration">The settings of the API.</param>
    /// <returns>The same service collection for chaining.</returns>
    public static IServiceCollection AddHermesAdapters(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddHermesPersistence(configuration.GetDatabaseConnectionString());
        services.AddHermesSecurityAdapters();
        services.AddHermesHangfireJobAdapters();
        services.AddHermesNewsApiClient();
        return services;
    }
}

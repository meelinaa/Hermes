namespace Hermes.Api.Hosting.DependencyInjection;

/// <summary>
/// Adds what the Hangfire dashboard needs.
/// </summary>
public static class HangfireDashboardServiceCollectionExtensions
{
    /// <summary>
    /// Adds the options of the dashboard and the protection of its actions.
    /// </summary>
    /// <param name="services">The service collection.</param>
    /// <returns>The same service collection for chaining.</returns>
    public static IServiceCollection AddHermesHangfireDashboard(this IServiceCollection services)
    {
        services.AddOptions<HangfireDashboardOptions>()
            .BindConfiguration(HangfireDashboardOptions.SECTION_NAME)
            .ValidateDataAnnotations()
            .ValidateOnStart();

        // If this service exists, Hangfire checks a token for every action in the dashboard. Otherwise, another website
        // could start or delete jobs: browsers send the password of HTTP Basic authentication automatically (CSRF).
        services.AddAntiforgery();
        return services;
    }
}

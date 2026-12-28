namespace Hermes.Api.Hosting.Pipeline;

/// <summary>
/// The addresses of the health checks.
/// </summary>
public static class HealthCheckEndpointExtensions
{
    /// <summary>
    /// Offers one address that shows whether the process is running, and one that shows whether it can answer requests.
    /// </summary>
    /// <param name="app">The API.</param>
    public static void MapHermesHealthChecks(this WebApplication app)
    {
        app.MapHealthChecks(HealthCheckConstants.LIVE_PATH, new HealthCheckOptions { Predicate = _ => false });

        app.MapHealthChecks(HealthCheckConstants.READY_PATH, new HealthCheckOptions
        {
            Predicate = check => check.Tags.Contains(HealthCheckConstants.READY_TAG),
            ResponseWriter = HealthReportWriter.WriteAsync,
        });
    }
}

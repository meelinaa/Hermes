namespace Hermes.Api.Hosting.DependencyInjection;

/// <summary>
/// Adds the log (Serilog).
/// </summary>
public static class LoggingServiceCollectionExtensions
{
    /// <summary>
    /// Replaces the first simple log of <c>Program.cs</c> with the one from the settings.
    /// </summary>
    /// <param name="services">The service collection.</param>
    /// <param name="configuration">The settings of the API.</param>
    /// <returns>The same service collection for chaining.</returns>
    public static IServiceCollection AddHermesLogging(this IServiceCollection services, IConfiguration configuration) =>
        services.AddSerilog((_, logger) =>
        {
            logger
                .ReadFrom.Configuration(configuration)
                .Enrich.FromLogContext()
                .Enrich.WithSpan()
                .Enrich.WithProperty("Application", "Hermes.Api");

            // Outputs in the settings replace this one, e.g. to write JSON with all properties.
            if (!configuration.GetSection("Serilog:WriteTo").Exists())
                logger.WriteTo.Console(outputTemplate: ConsoleLogFormat.TEMPLATE, formatProvider: CultureInfo.InvariantCulture);
        });
}

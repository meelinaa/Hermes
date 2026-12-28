namespace Hermes.Api.Hosting.DependencyInjection;

/// <summary>
/// Adds traces and metrics (OpenTelemetry).
/// </summary>
public static class TelemetryServiceCollectionExtensions
{
    /// <summary>
    /// Collects traces and metrics and sends them with OTLP, if this is turned on in the settings.
    /// </summary>
    /// <param name="services">The service collection.</param>
    /// <param name="configuration">The settings of the API.</param>
    /// <param name="environment">The environment, e.g. "Production". It is part of all traces and metrics.</param>
    /// <returns>The same service collection for chaining.</returns>
    public static IServiceCollection AddHermesTelemetry(this IServiceCollection services, IConfiguration configuration, IHostEnvironment environment)
    {
        HermesTelemetryOptions options = configuration.GetSection(HermesTelemetryOptions.SECTION_NAME).Get<HermesTelemetryOptions>()
            ?? new HermesTelemetryOptions();
        if (!options.Enabled)
            return services;

        string serviceName = string.IsNullOrWhiteSpace(options.ServiceName) ? "Hermes.Api" : options.ServiceName;

        services.AddOpenTelemetry()
            .ConfigureResource(resource => resource
                .AddService(serviceName, serviceNamespace: "Hermes", serviceVersion: null, autoGenerateServiceInstanceId: true)
                .AddAttributes([new("deployment.environment", environment.EnvironmentName)]))
            .WithTracing(traces => traces
                // Keeps every trace, so tests and local development see all of them. With a lot of traffic in production,
                // consider keeping only a part of them (e.g. TraceIdRatioBasedSampler).
                .SetSampler(new AlwaysOnSampler())
                .AddSource(ActivitySourceConstants.HANGFIRE)
                .AddAspNetCoreInstrumentation(requests =>
                {
                    requests.RecordException = true;
                    // Monitoring tools and the open dashboard send these requests all the time.
                    requests.Filter = context => !context.Request.Path.StartsWithSegments("/health")
                        && !context.Request.Path.StartsWithSegments(HangfireDashboardOptions.PATH);
                })
                .AddHttpClientInstrumentation()
                .AddOtlpExporter(exporter => OtlpExporterSetup.ConfigureTraces(exporter, options)))
            .WithMetrics(metrics => metrics
                .AddMeter(HermesMetrics.METER_NAME)
                .AddAspNetCoreInstrumentation()
                .AddRuntimeInstrumentation()
                .AddOtlpExporter(exporter => OtlpExporterSetup.ConfigureMetrics(exporter, options)));

        return services;
    }
}

namespace Hermes.Worker.Hosting;

/// <summary>
/// Adds traces and metrics (OpenTelemetry).
/// </summary>
public static class OpenTelemetryWorkerHostBuilderExtensions
{
    /// <summary>
    /// Collects traces and metrics and sends them with OTLP, if this is turned on in the settings.
    /// </summary>
    /// <param name="builder">The worker.</param>
    /// <returns>The same builder for chaining.</returns>
    public static HostApplicationBuilder AddHermesWorkerOpenTelemetry(this HostApplicationBuilder builder)
    {
        HermesWorkerTelemetryOptions options =
            builder.Configuration.GetSection(HermesWorkerTelemetryOptions.SECTION_NAME).Get<HermesWorkerTelemetryOptions>()
            ?? new HermesWorkerTelemetryOptions();
        if (!options.Enabled)
            return builder;

        string serviceName = string.IsNullOrWhiteSpace(options.ServiceName) ? "Hermes.Worker" : options.ServiceName;

        builder.Services.AddOpenTelemetry()
            .ConfigureResource(resource => resource
                .AddService(serviceName, serviceNamespace: "Hermes", serviceVersion: null, autoGenerateServiceInstanceId: true)
                .AddAttributes([new("deployment.environment", builder.Environment.EnvironmentName)]))
            .WithTracing(traces => traces
                // Keeps every trace, so tests and local development see all of them. With a lot of traffic in production,
                // consider keeping only a part of them (e.g. TraceIdRatioBasedSampler).
                .SetSampler(new AlwaysOnSampler())
                .AddSource(ActivitySourceConstants.HANGFIRE)
                .AddEntityFrameworkCoreInstrumentation()
                .AddHttpClientInstrumentation()
                .AddOtlpExporter(exporter => OtlpExporterSetup.ConfigureTraces(exporter, options)))
            .WithMetrics(metrics => metrics
                .AddMeter(HermesMetrics.METER_NAME)
                .AddHttpClientInstrumentation()
                .AddRuntimeInstrumentation()
                .AddOtlpExporter(exporter => OtlpExporterSetup.ConfigureMetrics(exporter, options)));

        return builder;
    }
}

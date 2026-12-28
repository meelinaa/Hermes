namespace Hermes.Api.Hosting.Support.Telemetry;

/// <summary>
/// Decides where OpenTelemetry sends traces and metrics.
/// </summary>
internal static class OtlpExporterSetup
{
    /// <summary>
    /// Sends the traces to <see cref="HermesTelemetryOptions.OtlpEndpoint"/>.
    /// </summary>
    /// <param name="exporter">The exporter for the traces.</param>
    /// <param name="options">The settings of the API.</param>
    public static void ConfigureTraces(OtlpExporterOptions exporter, HermesTelemetryOptions options)
    {
        bool useHttp = string.Equals(options.Protocol, "http", StringComparison.OrdinalIgnoreCase)
            || string.Equals(options.Protocol, "httpprotobuf", StringComparison.OrdinalIgnoreCase);
        exporter.Protocol = useHttp ? OtlpExportProtocol.HttpProtobuf : OtlpExportProtocol.Grpc;

        if (Uri.TryCreate(options.OtlpEndpoint, UriKind.Absolute, out Uri? endpoint))
            exporter.Endpoint = endpoint;

        if (!string.IsNullOrWhiteSpace(options.OtlpHeaders))
            exporter.Headers = options.OtlpHeaders;
    }

    /// <summary>
    /// Sends the metrics to <see cref="HermesTelemetryOptions.MetricsEndpoint"/> if it is set, otherwise like the traces.
    /// </summary>
    /// <param name="exporter">The exporter for the metrics.</param>
    /// <param name="options">The settings of the API.</param>
    public static void ConfigureMetrics(OtlpExporterOptions exporter, HermesTelemetryOptions options)
    {
        ConfigureTraces(exporter, options);
        if (Uri.TryCreate(options.MetricsEndpoint, UriKind.Absolute, out Uri? endpoint))
        {
            exporter.Protocol = OtlpExportProtocol.HttpProtobuf;
            exporter.Endpoint = endpoint;
        }
    }
}

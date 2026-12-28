namespace Hermes.Worker.Hosting;

/// <summary>
/// Adds the log (Serilog).
/// </summary>
public static class SerilogWorkerHostBuilderExtensions
{
    /// <summary>
    /// Replaces the first simple log of <c>Program.cs</c> with the one from the settings.
    /// </summary>
    /// <param name="builder">The worker.</param>
    /// <returns>The same builder for chaining.</returns>
    public static HostApplicationBuilder UseHermesWorkerSerilog(this HostApplicationBuilder builder)
    {
        LoggerConfiguration configuration = new LoggerConfiguration()
            .ReadFrom.Configuration(builder.Configuration)
            .Enrich.FromLogContext()
            .Enrich.WithSpan()
            .Enrich.WithProperty("Application", "Hermes.Worker");

        // Outputs in the settings replace this one, e.g. to write JSON with all properties.
        if (!builder.Configuration.GetSection("Serilog:WriteTo").Exists())
            configuration.WriteTo.Console(outputTemplate: ConsoleLogFormat.TEMPLATE, formatProvider: CultureInfo.InvariantCulture);

        Log.Logger = configuration.CreateLogger();

        builder.Logging.ClearProviders();
        builder.Logging.AddSerilog(Log.Logger, dispose: true);

        return builder;
    }
}

using System.Globalization;
using Hermes.Application.Logging;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using Serilog;
using Serilog.Enrichers.Span;

namespace Hermes.Worker.Hosting;

public static class WorkerSerilogBootstrapHelper
{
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

using Serilog;

using Hermes.Worker.Hosting;

WorkerSerilogBootstrapService.InitializeBootstrapLogger();

try
{
    HostApplicationBuilder builder = Host.CreateApplicationBuilder(args);

    builder.UseHermesWorkerSerilog();
    builder.AddHermesWorkerOpenTelemetry();

    builder.AddHermesWorker();

    IHost host = builder.Build();

    host.LogSmtpDevHints();
    host.AddHermesRecurringJobs();

    host.Run();
}
catch (Exception ex)
{
    Log.Fatal(ex, "Hermes.Worker terminated unexpectedly");
    throw;
}
finally
{
    Log.CloseAndFlush();
}

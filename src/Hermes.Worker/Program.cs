// Writes errors to the console that happen before the log from the settings is ready.
Log.Logger = new LoggerConfiguration().WriteTo.Console(formatProvider: CultureInfo.InvariantCulture).CreateBootstrapLogger();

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

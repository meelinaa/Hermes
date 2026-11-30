using Serilog;

using Hermes.Api.Hosting;

SerilogBootstrapHelper.InitializeGlobalLogger();

try
{
    var builder = WebApplication.CreateBuilder(args);

    builder.AddHermesOpenTelemetry();
    builder.Host.UseHermesSerilog();

    // The largest possible newsletter has 14 KB. The default limit is 28.6 MB, also for visitors (H10).
    builder.WebHost.ConfigureKestrel(options => options.Limits.MaxRequestBodySize = 64 * 1024);

    builder.Services.AddHermesApiServices(builder.Configuration, builder.Environment);

    var app = builder.Build();
    Log.Information("Built WebApplication");

    app.UseHermesApiPipeline();

    Log.Information("Hermes.Api started");
    app.Run();
}
catch (Exception ex)
{
    Log.Fatal(ex, "Application terminated unexpectedly");
    throw;
}
finally
{
    Log.CloseAndFlush();
}

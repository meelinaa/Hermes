// Writes errors to the console that happen before the log from the settings is ready.
Log.Logger = new LoggerConfiguration().WriteTo.Console(formatProvider: CultureInfo.InvariantCulture).CreateBootstrapLogger();

try
{
    WebApplicationBuilder builder = WebApplication.CreateBuilder(args);

    // Monitoring
    builder.Services.AddHermesLogging(builder.Configuration);
    builder.Services.AddHermesTelemetry(builder.Configuration, builder.Environment);
    builder.Services.AddHermesHealthChecks();

    // Use cases and what they need: database, security, news API, and jobs for the worker
    builder.Services.AddHermesInteractiveUseCases();
    builder.Services.AddHermesApplicationOptions();
    builder.Services.AddHermesAdapters(builder.Configuration);
    builder.Services.AddHermesHangfireClient(builder.Configuration);
    builder.Services.AddHermesHangfireDashboard();

    // Requests and responses
    builder.Services.AddHermesControllers();
    builder.Services.AddHermesErrorHandling();
    builder.Services.AddHermesOpenApi(builder.Configuration);

    // Protection
    builder.Services.AddHermesAuthentication();
    builder.Services.AddHermesAuthorization();
    builder.Services.AddHermesCors(builder.Configuration, builder.Environment);
    builder.Services.AddHermesForwardedHeaders(builder.Configuration);
    builder.Services.AddHermesRateLimiting(builder.Configuration);
    builder.Services.AddHermesRequestLimits();

    WebApplication app = builder.Build();

    app.UseHermesMiddleware();

    app.MapHermesOpenApi();
    app.MapHermesHealthChecks();
    app.MapHermesHangfireDashboard();
    app.MapControllers();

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

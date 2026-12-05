namespace Hermes.Api.Hosting;

/// <summary>
/// Extension methods for configuring the ASP.NET Core HTTP request processing pipeline for Hermes API.
/// </summary>
public static class ApiApplicationPipelineExtensions
{
    /// <summary>Indented, so the health report is easy to read. Created once, because creating options is expensive.</summary>
    private static readonly JsonSerializerOptions _healthReportJson = new() { WriteIndented = true };

    /// <summary>
    /// Configures the HTTP request pipeline including correlation middleware, exception handling, rate limiting, authentication, and endpoint mapping.
    /// </summary>
    /// <param name="app">The WebApplication host instance.</param>
    public static void UseHermesApiPipeline(this WebApplication app)
    {
        // Must run first so rate limiting, logging and HTTPS detection see the real client IP / scheme behind a trusted proxy.
        app.UseForwardedHeaders();
        app.UseMiddleware<CorrelationIdMiddleware>();
        app.UseMiddleware<SecurityHeadersMiddleware>();

        // Must run before the exception handler so it logs the final status code.
        app.UseSerilogRequestLogging(options =>
        {
            options.MessageTemplate = "HTTP {RequestMethod} {RequestPath} responded {StatusCode} in {Elapsed:0.0000} ms";
            options.EnrichDiagnosticContext = (diagnosticContext, httpContext) =>
            {
                string? correlationId = httpContext.Items[CorrelationIdConstants.HTTP_CONTEXT_ITEM_KEY]?.ToString();
                if (!string.IsNullOrEmpty(correlationId))
                    diagnosticContext.Set(CorrelationIdConstants.LOG_PROPERTY, correlationId);
            };
        });

        app.UseExceptionHandler();

        // Must run after the exception handler. Otherwise, the handler treats a timeout like a request canceled by the
        // client and returns an empty 499 instead of the 504 response.
        app.UseRequestTimeouts();

        // Must run before everything that rejects requests without a body, e.g. without a token.
        app.UseStatusCodePages();

        app.MapHermesOpenApi();

        if (!app.Environment.IsDevelopment())
        {
            app.UseHttpsRedirection();
        }

        app.UseCors("FrontendPolicy");

        app.UseRateLimiter();

        app.UseAuthentication();
        app.UseAuthorization();

        app.MapHealthChecks("/health/live", new HealthCheckOptions
        {
            Predicate = _ => false
        });

        app.MapHealthChecks("/health/ready", new HealthCheckOptions
        {
            Predicate = check => check.Tags.Contains("ready"),
            ResponseWriter = static async (context, report) =>
            {
                context.Response.ContentType = "application/json";
                HealthReportResponse response = new(
                    report.Status.ToString(),
                    [.. report.Entries.Select(entry => new HealthCheckEntryResponse(entry.Key, entry.Value.Status.ToString(), entry.Value.Description))],
                    report.TotalDuration);
                await context.Response.WriteAsync(JsonSerializer.Serialize(response, _healthReportJson));
            }
        });

        app.MapHermesHangfireDashboard();
        app.MapControllers();
    }
}

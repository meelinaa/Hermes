namespace Hermes.Api.Hosting.Pipeline;

/// <summary>
/// The steps that every request goes through before it reaches an endpoint.
/// </summary>
public static class MiddlewarePipelineExtensions
{
    /// <summary>
    /// Adds the steps. Their order matters.
    /// </summary>
    /// <param name="app">The API.</param>
    public static void UseHermesMiddleware(this WebApplication app)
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

        if (!app.Environment.IsDevelopment())
            app.UseHttpsRedirection();

        app.UseCors(CorsPolicyConstants.FRONTEND);
        app.UseRateLimiter();
        app.UseAuthentication();
        app.UseAuthorization();
    }
}

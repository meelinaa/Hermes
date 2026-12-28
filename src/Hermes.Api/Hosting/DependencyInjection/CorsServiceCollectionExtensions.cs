namespace Hermes.Api.Hosting.DependencyInjection;

/// <summary>
/// Adds the rule for websites on other addresses (CORS).
/// </summary>
public static class CorsServiceCollectionExtensions
{
    /// <summary>
    /// Lets the websites in <c>Cors:AllowedOrigins</c> call the API. The Hermes website forwards its requests, so it does not
    /// need this.
    /// </summary>
    /// <param name="services">The service collection.</param>
    /// <param name="configuration">The settings of the API.</param>
    /// <param name="environment">The environment. In production, the addresses must be safe.</param>
    /// <returns>The same service collection for chaining.</returns>
    public static IServiceCollection AddHermesCors(this IServiceCollection services, IConfiguration configuration, IHostEnvironment environment)
    {
        string[] allowedOrigins = configuration.GetSection("Cors:AllowedOrigins").Get<string[]>() ?? [];
        if (environment.IsProduction())
            AllowedOriginsGuard.EnsureSafeForProduction(allowedOrigins);

        if (allowedOrigins.Length > 0)
            Log.Information("Allowed CORS origins: {AllowedOrigins}", string.Join(", ", allowedOrigins));

        return services.AddCors(options => options.AddPolicy(CorsPolicyConstants.FRONTEND, policy => policy
            .WithOrigins(allowedOrigins)
            .AllowAnyMethod()
            .AllowAnyHeader()
            // Lets the website read the wait time of 429 responses.
            .WithExposedHeaders(HeaderNames.RetryAfter)));
    }
}

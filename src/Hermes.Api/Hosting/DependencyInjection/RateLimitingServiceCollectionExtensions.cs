namespace Hermes.Api.Hosting.DependencyInjection;

/// <summary>
/// Adds the rate limits.
/// </summary>
public static class RateLimitingServiceCollectionExtensions
{
    /// <summary>
    /// Adds all limits of <see cref="RateLimits"/>. Tests turn them off with <c>RateLimiting:Enabled</c>.
    /// </summary>
    /// <param name="services">The service collection.</param>
    /// <param name="configuration">The settings of the API.</param>
    /// <returns>The same service collection for chaining.</returns>
    public static IServiceCollection AddHermesRateLimiting(this IServiceCollection services, IConfiguration configuration)
    {
        bool isEnabled = configuration.GetValue("RateLimiting:Enabled", true);

        return services.AddRateLimiter(options =>
        {
            options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
            options.OnRejected = RateLimitResponse.WriteAsync;

            foreach ((string policy, int permitsPerMinute) in RateLimits.PermitsPerMinute)
            {
                options.AddPolicy(policy, httpContext => isEnabled
                    ? ClientIpPartition.Create(httpContext, permitsPerMinute)
                    : RateLimitPartition.GetNoLimiter("off"));
            }
        });
    }
}

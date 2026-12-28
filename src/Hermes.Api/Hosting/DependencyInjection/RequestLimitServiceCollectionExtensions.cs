namespace Hermes.Api.Hosting.DependencyInjection;

/// <summary>
/// Adds the limits for a single request: how large it may be, and how long it may take.
/// </summary>
public static class RequestLimitServiceCollectionExtensions
{
    /// <summary>The largest possible newsletter has 14 KB. The default limit is 28.6 MB, also for visitors.</summary>
    private const int MAX_REQUEST_BODY_BYTES = 64 * 1024;

    /// <summary>
    /// Limits the size of a request to 64 KB, and its duration to 30 seconds.
    /// </summary>
    /// <param name="services">The service collection.</param>
    /// <returns>The same service collection for chaining.</returns>
    public static IServiceCollection AddHermesRequestLimits(this IServiceCollection services)
    {
        services.Configure<KestrelServerOptions>(options => options.Limits.MaxRequestBodySize = MAX_REQUEST_BODY_BYTES);

        return services.AddRequestTimeouts(options => options.DefaultPolicy = new RequestTimeoutPolicy
        {
            Timeout = TimeSpan.FromSeconds(30),
            WriteTimeoutResponse = TimeoutResponse.WriteAsync,
        });
    }
}

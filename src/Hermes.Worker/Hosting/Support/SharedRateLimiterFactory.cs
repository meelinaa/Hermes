namespace Hermes.Worker.Hosting.Support;

/// <summary>
/// Creates limits that all workers share.
/// </summary>
internal static class SharedRateLimiterFactory
{
    /// <summary>
    /// Creates a limiter for five calls per second in total across all workers.
    /// </summary>
    /// <param name="services">Contains the connection to Redis.</param>
    /// <param name="key">The name of the limit in Redis.</param>
    /// <returns>The limiter.</returns>
    public static RedisRateLimiter Create(IServiceProvider services, string key) =>
        new(services.GetRequiredService<IConnectionMultiplexer>(),
            key,
            limit: 5,
            window: TimeSpan.FromSeconds(1),
            services.GetRequiredService<ILogger<RedisRateLimiter>>());
}

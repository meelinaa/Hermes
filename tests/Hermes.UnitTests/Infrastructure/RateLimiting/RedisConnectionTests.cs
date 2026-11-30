using System.Diagnostics;
using Hermes.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using StackExchange.Redis;
using Xunit;

namespace Hermes.UnitTests.Infrastructure.RateLimiting;

/// <summary>
/// Verifies the settings for the connection to Redis.
/// </summary>
public sealed class RedisConnectionTests
{
    /// <summary>
    /// Tests that a missing Redis does not stop the worker (M3). Commands fail right away, so mails do not have to wait.
    /// With the default settings, each command would wait five seconds.
    /// </summary>
    [Fact]
    public async Task Commands_Should_FailImmediately_When_RedisIsNotAvailable()
    {
        // Arrange
        ServiceCollection services = new();
        services.AddHermesRedis("127.0.0.1:1,connectTimeout=500,connectRetry=1");
        await using ServiceProvider provider = services.BuildServiceProvider();
        IDatabase redis = provider.GetRequiredService<IConnectionMultiplexer>().GetDatabase();

        // Act
        Stopwatch time = Stopwatch.StartNew();
        await Assert.ThrowsAsync<RedisConnectionException>(() => redis.StringGetAsync("key"));

        // Assert
        Assert.InRange(time.Elapsed.TotalSeconds, 0, 2);
    }
}

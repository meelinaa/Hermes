using System.Diagnostics;
using System.Threading.RateLimiting;
using Hermes.Infrastructure.Adapters.Outbound.RateLimiting;
using Hermes.UnitTests.TestHelpers;
using Microsoft.Extensions.Logging;
using StackExchange.Redis;
using Testcontainers.Redis;

namespace Hermes.IntegrationTests.RateLimiting;

/// <summary>
/// Contains integration tests for <see cref="RedisRateLimiter"/> with a real Redis server.
/// </summary>
[Trait("Integration", "Docker")]
public sealed class RedisRateLimiterIntegrationTests : IAsyncLifetime
{
    private static readonly TimeSpan _longWindow = RedisRateLimiter.MaxWait * 2;

    private readonly RedisContainer _redisContainer = new RedisBuilder("redis:7-alpine").WithCleanUp(true).Build();
    private readonly CapturingLogger<RedisRateLimiter> _logger = new();
    private IConnectionMultiplexer _redis = null!;

    public async Task InitializeAsync()
    {
        await _redisContainer.StartAsync();
        _redis = await ConnectAsync();
    }

    public async Task DisposeAsync()
    {
        await _redis.DisposeAsync();
        await _redisContainer.DisposeAsync();
    }

    /// <summary>
    /// Tests that calls above the limit wait for the next period instead of being rejected (M2). A period starts with its
    /// first call. If further calls started it again, it would never end while there are many calls.
    /// </summary>
    [Fact]
    public async Task Call_Should_WaitForNextPeriod_When_LimitIsReached()
    {
        using RedisRateLimiter limiter = CreateLimiter(limit: 2, TimeSpan.FromSeconds(3));
        Stopwatch time = Stopwatch.StartNew();

        Assert.True(await IsAcquiredAsync(limiter));
        await Task.Delay(TimeSpan.FromSeconds(2));
        Assert.True(await IsAcquiredAsync(limiter));
        Assert.True(await IsAcquiredAsync(limiter));

        Assert.InRange(time.Elapsed.TotalSeconds, 2.9, 4.5);
    }

    /// <summary>
    /// Tests that a call is rejected right away if it would have to wait too long. The result says when to try again (L15).
    /// </summary>
    [Fact]
    public async Task Call_Should_BeRejected_When_WaitWouldBeTooLong()
    {
        // Arrange
        using RedisRateLimiter limiter = CreateLimiter(limit: 1, _longWindow);
        Assert.True(await IsAcquiredAsync(limiter));

        // Act
        Stopwatch time = Stopwatch.StartNew();
        using RateLimitLease lease = await limiter.AcquireAsync();

        // Assert
        Assert.False(lease.IsAcquired);
        Assert.InRange(time.Elapsed, TimeSpan.Zero, TimeSpan.FromSeconds(5));
        Assert.True(lease.TryGetMetadata(MetadataName.RetryAfter, out TimeSpan retryAfter));
        Assert.InRange(retryAfter, _longWindow - TimeSpan.FromSeconds(5), _longWindow);
    }

    /// <summary>
    /// Tests that several permits at once also count as several (L15). Asking for none only checks whether there are any
    /// left. More permits than the limit are never possible, and blocking calls are not supported.
    /// </summary>
    [Fact]
    public async Task Permits_Should_BeCountedCorrectly()
    {
        using RedisRateLimiter limiter = CreateLimiter(limit: 5, _longWindow);

        Assert.True(await IsAcquiredAsync(limiter, 3));
        Assert.False(await IsAcquiredAsync(limiter, 3));
        Assert.True(await IsAcquiredAsync(limiter, 0));
        Assert.True(await IsAcquiredAsync(limiter, 2));
        Assert.False(await IsAcquiredAsync(limiter, 0));

        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => IsAcquiredAsync(limiter, 6));
        Assert.Throws<NotSupportedException>(() => limiter.AttemptAcquire());
    }

    /// <summary>
    /// Tests that two workers together never exceed the limit, even with many calls at once. Other keys are independent.
    /// </summary>
    [Fact]
    public async Task Workers_Should_ShareLimitPerKey()
    {
        // Arrange
        await using IConnectionMultiplexer otherConnection = await ConnectAsync();
        string key = Guid.NewGuid().ToString("N");
        using RedisRateLimiter firstWorker = CreateLimiter(limit: 5, _longWindow, key);
        using RedisRateLimiter secondWorker = CreateLimiter(limit: 5, _longWindow, key, otherConnection);
        using RedisRateLimiter otherKey = CreateLimiter(limit: 5, _longWindow);

        // Act
        bool[] results = await Task.WhenAll(
            Enumerable.Range(0, 40).Select(i => Task.Run(() => IsAcquiredAsync(i % 2 == 0 ? firstWorker : secondWorker))));

        // Assert
        Assert.Equal(5, results.Count(isAcquired => isAcquired));
        Assert.True(await IsAcquiredAsync(otherKey));
    }

    /// <summary>
    /// Tests that a waiting call can be canceled, e.g. when the worker stops.
    /// </summary>
    [Fact]
    public async Task WaitingCall_Should_BeCancelable()
    {
        using RedisRateLimiter limiter = CreateLimiter(limit: 1, RedisRateLimiter.MaxWait - TimeSpan.FromSeconds(5));
        Assert.True(await IsAcquiredAsync(limiter));
        using CancellationTokenSource cancellation = new(TimeSpan.FromMilliseconds(200));

        Stopwatch time = Stopwatch.StartNew();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(async () => await limiter.AcquireAsync(1, cancellation.Token));

        Assert.InRange(time.Elapsed.TotalSeconds, 0, 5);
    }

    /// <summary>
    /// Tests that the limiter counts on its own while Redis does not respond (M3), and uses Redis again afterwards. It
    /// logs each change only once, not for each call.
    /// </summary>
    [Fact]
    public async Task Limiter_Should_CountOnItsOwn_While_RedisDoesNotRespond()
    {
        // Arrange
        await using IConnectionMultiplexer redis = await ConnectAsync(asyncTimeout: 500);
        using RedisRateLimiter limiter = CreateLimiter(limit: 2, TimeSpan.FromSeconds(3), redis: redis);
        Assert.True(await IsAcquiredAsync(limiter));
        Assert.Empty(_logger.Entries);

        // Act and assert 1: two calls at once are allowed, and the third has to wait
        await _redisContainer.PauseAsync();
        Stopwatch time = Stopwatch.StartNew();
        Assert.All(await Task.WhenAll(IsAcquiredAsync(limiter), IsAcquiredAsync(limiter)), isAcquired => Assert.True(isAcquired));
        Assert.True(await IsAcquiredAsync(limiter));
        Assert.InRange(time.Elapsed.TotalSeconds, 2.9, 15);
        Assert.Equal(
            (LogLevel.Warning, true),
            (Assert.Single(_logger.Entries).Level, _logger.Entries[0].Message.StartsWith("Redis is not available")));

        // Act and assert 2
        await _redisContainer.UnpauseAsync();
        Assert.True(await IsAcquiredAsync(limiter));
        Assert.Equal((2, LogLevel.Information), (_logger.Entries.Count, _logger.Entries[1].Level));
    }

    private async Task<IConnectionMultiplexer> ConnectAsync(int asyncTimeout = 5000) =>
        await ConnectionMultiplexer.ConnectAsync($"{_redisContainer.GetConnectionString()},asyncTimeout={asyncTimeout}");

    private RedisRateLimiter CreateLimiter(int limit, TimeSpan window, string? key = null, IConnectionMultiplexer? redis = null) =>
        new(redis ?? _redis, key ?? Guid.NewGuid().ToString("N"), limit, window, _logger);

    private static async Task<bool> IsAcquiredAsync(RedisRateLimiter limiter, int permits = 1)
    {
        using RateLimitLease lease = await limiter.AcquireAsync(permits);
        return lease.IsAcquired;
    }
}

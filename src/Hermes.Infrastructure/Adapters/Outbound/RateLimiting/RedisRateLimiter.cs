using System.Diagnostics;
using System.Threading.RateLimiting;
using Microsoft.Extensions.Logging;
using StackExchange.Redis;

namespace Hermes.Infrastructure.Adapters.Outbound.RateLimiting;

/// <summary>
/// Limits how often something may happen per period in total across all workers, e.g. five mails per second. Redis does the
/// counting. Once the limit is reached, calls wait for the next period. If Redis is not available, each worker counts on
/// its own, because the exact limit is less important than the calls themselves.
/// </summary>
public sealed class RedisRateLimiter : RateLimiter
{
    /// <summary>
    /// The longest time a call waits. If it would have to wait longer, it is rejected.
    /// </summary>
    public static readonly TimeSpan MaxWait = TimeSpan.FromSeconds(30);

    // Counts the permits and returns 0, or returns the milliseconds until the next period if there are not enough left.
    private const string SCRIPT = """
        local used = tonumber(redis.call('GET', KEYS[1]) or '0')
        if used + math.max(tonumber(ARGV[1]), 1) > tonumber(ARGV[2]) then
            return math.max(redis.call('PTTL', KEYS[1]), 1)
        end
        redis.call('INCRBY', KEYS[1], ARGV[1])
        if used == 0 then
            redis.call('PEXPIRE', KEYS[1], ARGV[3])
        end
        return 0
        """;

    private readonly IConnectionMultiplexer _redis;
    private readonly string _key;
    private readonly int _limit;
    private readonly TimeSpan _window;
    private readonly ILogger<RedisRateLimiter> _logger;
    private readonly FixedWindowRateLimiter _localLimiter;
    private bool _isRedisUnavailable;

    /// <param name="redis">The connection to Redis.</param>
    /// <param name="key">Calls with the same key share their limit.</param>
    /// <param name="limit">How many calls are allowed per period.</param>
    /// <param name="window">How long a period is.</param>
    /// <param name="logger">The logger.</param>
    public RedisRateLimiter(IConnectionMultiplexer redis, string key, int limit, TimeSpan window, ILogger<RedisRateLimiter> logger)
    {
        _redis = redis;
        _key = key;
        _limit = limit;
        _window = window;
        _logger = logger;
        _localLimiter = new FixedWindowRateLimiter(new FixedWindowRateLimiterOptions { PermitLimit = limit, Window = window });
    }

    /// <inheritdoc />
    public override TimeSpan? IdleDuration => null;

    /// <inheritdoc />
    public override RateLimiterStatistics? GetStatistics() => null;

    /// <inheritdoc />
    protected override RateLimitLease AttemptAcquireCore(int permitCount) =>
        throw new NotSupportedException("Use AcquireAsync. Otherwise, the thread would be blocked until Redis responds.");

    /// <inheritdoc />
    protected override async ValueTask<RateLimitLease> AcquireAsyncCore(int permitCount, CancellationToken cancellationToken)
    {
        ArgumentOutOfRangeException.ThrowIfGreaterThan(permitCount, _limit);

        long start = Stopwatch.GetTimestamp();
        while (await TryAcquireAsync(permitCount).ConfigureAwait(false) is { } wait)
        {
            if (Stopwatch.GetElapsedTime(start) + wait > MaxWait)
                return new Lease(wait);

            await Task.Delay(wait, cancellationToken).ConfigureAwait(false);
        }

        return new Lease(retryAfter: null);
    }

    /// <inheritdoc />
    protected override void Dispose(bool disposing)
    {
        if (disposing)
            _localLimiter.Dispose();

        base.Dispose(disposing);
    }

    /// <returns>How long to wait before the next try, or null if the call is allowed.</returns>
    private async Task<TimeSpan?> TryAcquireAsync(int permitCount)
    {
        try
        {
            long wait = (long)await _redis.GetDatabase()
                .ScriptEvaluateAsync(SCRIPT, [_key], [permitCount, _limit, (long)_window.TotalMilliseconds])
                .ConfigureAwait(false);
            if (Interlocked.Exchange(ref _isRedisUnavailable, false))
                _logger.LogInformation("Redis is available again, so all workers share the limit {Key} again.", _key);

            return wait == 0 ? null : TimeSpan.FromMilliseconds(wait);
        }
        catch (Exception exception) when (exception is RedisException or RedisTimeoutException)
        {
            if (!Interlocked.Exchange(ref _isRedisUnavailable, true))
                _logger.LogWarning(exception, "Redis is not available, so each worker applies the limit {Key} on its own for now.", _key);

            using RateLimitLease lease = _localLimiter.AttemptAcquire(permitCount);
            return lease.IsAcquired ? null : _window;
        }
    }

    private sealed class Lease(TimeSpan? retryAfter) : RateLimitLease
    {
        public override bool IsAcquired => retryAfter is null;

        public override IEnumerable<string> MetadataNames => retryAfter is null ? [] : [MetadataName.RetryAfter.Name];

        public override bool TryGetMetadata(string metadataName, out object? metadata)
        {
            metadata = metadataName == MetadataName.RetryAfter.Name ? retryAfter : null;
            return metadata is not null;
        }
    }
}

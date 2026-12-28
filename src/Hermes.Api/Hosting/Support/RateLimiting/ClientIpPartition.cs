namespace Hermes.Api.Hosting.Support.RateLimiting;

/// <summary>
/// Counts the requests of each IP address separately.
/// </summary>
internal static class ClientIpPartition
{
    /// <summary>
    /// Finds the counter for the address of a request. Values that the client can choose (headers, body) must never be part of
    /// the key. Otherwise, changing them would reset the limit. Behind a reverse proxy, the address comes from
    /// <c>X-Forwarded-For</c>, but only if the proxy is trusted.
    /// </summary>
    /// <param name="httpContext">The request.</param>
    /// <param name="permitsPerMinute">How many requests the address may send per minute.</param>
    /// <returns>The counter.</returns>
    public static RateLimitPartition<string> Create(HttpContext httpContext, int permitsPerMinute) =>
        RateLimitPartition.GetFixedWindowLimiter(
            "ip:" + (httpContext.Connection.RemoteIpAddress?.ToString() ?? "unknown-ip"),
            _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = permitsPerMinute,
                Window = TimeSpan.FromMinutes(1),
                QueueLimit = 0,
            });
}

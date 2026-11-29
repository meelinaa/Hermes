using Hermes.Domain.ValueObjects;

namespace Hermes.Application.Ports.Outbound.Persistence;

/// <summary>
/// Daily limit for one counter of requests to the news API.
/// </summary>
/// <param name="Scope">The name of the counter.</param>
/// <param name="MaxRequests">The maximum number of requests per day.</param>
public sealed record NewsApiUsageLimit(string Scope, int MaxRequests)
{
    /// <summary>All requests, including newsletters.</summary>
    public static NewsApiUsageLimit Total(int maxRequests) => new("total", maxRequests);

    /// <summary>Live searches of all users.</summary>
    public static NewsApiUsageLimit Previews(int maxRequests) => new("preview", maxRequests);

    /// <summary>Live searches of one user.</summary>
    public static NewsApiUsageLimit PreviewsOfUser(UserId userId, int maxRequests) => new($"user:{userId.Value}", maxRequests);
}

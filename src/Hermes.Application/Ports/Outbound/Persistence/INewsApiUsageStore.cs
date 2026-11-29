namespace Hermes.Application.Ports.Outbound.Persistence;

/// <summary>
/// Counts requests to the news API per day. The API and the worker share the counters, because they use the same API key.
/// </summary>
public interface INewsApiUsageStore
{
    /// <summary>
    /// Counts one request for every given limit, unless this would exceed one of them. In that case, nothing is counted.
    /// This is atomic, so parallel requests cannot exceed a limit either.
    /// </summary>
    /// <param name="day">The day in UTC.</param>
    /// <param name="limits">
    /// The limits that apply to the request. Shared limits must always be in the same order: user, previews, total.
    /// Otherwise, parallel requests can cause a deadlock.
    /// </param>
    /// <param name="cancellationToken">A token to observe while waiting for the async operation to complete.</param>
    /// <returns><see langword="true"/> if the request may be sent; <see langword="false"/> if a limit is reached.</returns>
    ValueTask<bool> TryReserveRequestAsync(
        DateOnly day,
        IReadOnlyList<NewsApiUsageLimit> limits,
        CancellationToken cancellationToken = default);
}

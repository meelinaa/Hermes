using Hermes.Application.DTOs.NewsArticle;
using Hermes.Application.Ports.Outbound.External;
using Microsoft.Extensions.Caching.Memory;

namespace Hermes.Infrastructure.Adapters.Outbound.External.NewsDataIo.Client;

/// <summary>
/// Keeps the results of live searches in memory. Its size is limited, because every entry needs a request that counts
/// towards the daily limit.
/// </summary>
/// <param name="cache">The in-memory cache.</param>
public sealed class MemoryNewsPreviewCache(IMemoryCache cache) : INewsPreviewCache
{
    private const string KEY_PREFIX = "news-preview:";

    /// <inheritdoc />
    public IReadOnlyList<NewsArticle>? Get(string key) => cache.Get<IReadOnlyList<NewsArticle>>(KEY_PREFIX + key);

    /// <inheritdoc />
    public void Set(string key, IReadOnlyList<NewsArticle> articles, TimeSpan duration) =>
        cache.Set(KEY_PREFIX + key, articles, duration);
}

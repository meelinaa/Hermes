using Hermes.Application.DTOs.NewsArticle;

namespace Hermes.Application.Ports.Outbound.External;

/// <summary>
/// Outbound port for fetching the latest news articles from an external provider.
/// </summary>
public interface INewsArticleProvider
{
    /// <summary>
    /// Checks whether the provider can answer a query. This does not send a request. Callers check it before they count a
    /// request towards the daily limit.
    /// </summary>
    /// <param name="query">The query.</param>
    /// <returns>Whether the provider can answer the query, and otherwise why not.</returns>
    NewsQuerySupport GetSupport(NewsArticleQueryDto query);

    /// <summary>
    /// Retrieves the latest news articles for a supported query.
    /// </summary>
    /// <param name="query">A query for which <see cref="GetSupport"/> returns <see cref="NewsQuerySupport.Supported"/>.</param>
    /// <param name="cancellationToken">A token to cancel the request.</param>
    /// <returns>The articles, or an empty list if nothing was found.</returns>
    Task<IReadOnlyList<NewsArticle>> GetLatestAsync(NewsArticleQueryDto query, CancellationToken cancellationToken = default);
}

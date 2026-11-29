using Hermes.Application.DTOs.NewsArticle;

namespace Hermes.Application.Ports.Outbound.External;

/// <summary>
/// Keeps the results of live searches for a short time. Repeating a search then does not use another request to the news API.
/// </summary>
public interface INewsPreviewCache
{
    /// <summary>
    /// Returns the stored result of a search.
    /// </summary>
    /// <param name="key">Identifies the search.</param>
    /// <returns>The articles, or <see langword="null"/> if there is no current result.</returns>
    IReadOnlyList<NewsArticle>? Get(string key);

    /// <summary>
    /// Stores the result of a search.
    /// </summary>
    /// <param name="key">Identifies the search.</param>
    /// <param name="articles">The articles; may be empty.</param>
    /// <param name="duration">How long the result may be used.</param>
    void Set(string key, IReadOnlyList<NewsArticle> articles, TimeSpan duration);
}

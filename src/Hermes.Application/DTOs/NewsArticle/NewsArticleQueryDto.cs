namespace Hermes.Application.DTOs.NewsArticle;

/// <summary>
/// The filters of a live search or a newsletter. They do not depend on the news provider, and each of them can be empty.
/// </summary>
public sealed class NewsArticleQueryDto
{
    /// <summary>
    /// Gets the search terms. A term can have several words. An article only has to match one of the terms.
    /// </summary>
    public IReadOnlyList<string> Keywords { get; init; } = [];

    /// <summary>
    /// Gets the categories in lowercase, e.g. "technology".
    /// </summary>
    public IReadOnlyList<string> Categories { get; init; } = [];

    /// <summary>
    /// Gets the language codes (ISO 639-1, lowercase).
    /// </summary>
    public IReadOnlyList<string> Languages { get; init; } = [];

    /// <summary>
    /// Gets the country codes (ISO 3166-1 alpha-2, lowercase).
    /// </summary>
    public IReadOnlyList<string> Countries { get; init; } = [];
}

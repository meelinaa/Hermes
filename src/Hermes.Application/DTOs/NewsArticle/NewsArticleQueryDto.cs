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
    /// Gets the categories. Each news provider translates them into its own.
    /// </summary>
    public IReadOnlyList<NewsCategory> Categories { get; init; } = [];

    /// <summary>
    /// Gets the languages.
    /// </summary>
    public IReadOnlyList<Language> Languages { get; init; } = [];

    /// <summary>
    /// Gets the countries.
    /// </summary>
    public IReadOnlyList<Country> Countries { get; init; } = [];
}

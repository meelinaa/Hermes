namespace Hermes.Infrastructure.Adapters.Outbound.External.Demo;

/// <summary>
/// Makes up articles for demo mode, so Hermes can be shown without an API key. It builds them from the search itself, so
/// almost every search finds something. The articles say that they are made up. They state no facts and have no source,
/// link, or image.
/// </summary>
public sealed class DemoNewsArticleProvider : INewsArticleProvider
{
    private const int MAX_ARTICLES = 9;
    private const string GENERAL_TOPIC = "Tagesgeschehen";

    /// <summary>Newsletters cut off descriptions after 150 characters.</summary>
    private const string DESCRIPTION =
        "Dieser Artikel ist erfunden, weil der Demo-Modus an ist. Im normalen Betrieb steht hier eine echte Nachricht.";

    private static readonly string[] _formats = ["Neues", "Hintergründe", "Interview", "Fragen und Antworten", "Kommentar", "Überblick"];

    /// <summary>
    /// Supports every filter, because the articles are made up. Like the real search, it needs at least one.
    /// </summary>
    public NewsQuerySupport GetSupport(NewsArticleQueryDto query)
    {
        ArgumentNullException.ThrowIfNull(query);
        return query.Keywords.Count + query.Categories.Count + query.Languages.Count + query.Countries.Count > 0
            ? NewsQuerySupport.Supported
            : NewsQuerySupport.KeywordRequired;
    }

    /// <inheritdoc />
    public Task<IReadOnlyList<NewsArticle>> GetLatestAsync(NewsArticleQueryDto query, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(query);

        IReadOnlyList<NewsCategory> categories = query.Categories;
        string[] topics = GetTopics(query);

        // Uses every topic once before using the next format, because a newsletter only contains the first five articles.
        List<NewsArticle> articles = [];
        for (int i = 0; i < Math.Min(MAX_ARTICLES, topics.Length * _formats.Length); i++)
        {
            articles.Add(new NewsArticle(
                ArticleId: $"demo-{i + 1}",
                Link: null,
                Title: $"Demo: {_formats[i / topics.Length]} zum Thema „{topics[i % topics.Length]}“",
                Description: DESCRIPTION,
                Category: categories.Count > 0 ? [NewsCategoryMapper.ToApiString(categories[i % categories.Count])] : null,
                ImageUrl: null,
                IsDemo: true));
        }

        return Task.FromResult<IReadOnlyList<NewsArticle>>(articles);
    }

    /// <summary>
    /// Returns the keywords of the search. If there are none, it returns the German names of the categories or a general topic.
    /// </summary>
    private static string[] GetTopics(NewsArticleQueryDto query)
    {
        IEnumerable<string> names = query.Keywords.Count > 0 ? query.Keywords : query.Categories.Select(GetGermanName);
        string[] topics = [.. names.Distinct(StringComparer.OrdinalIgnoreCase)];
        return topics.Length > 0 ? topics : [GENERAL_TOPIC];
    }

    private static string GetGermanName(NewsCategory category) => category switch
    {
        NewsCategory.Breaking => "Eilmeldungen",
        NewsCategory.Business => "Wirtschaft",
        NewsCategory.Crime => "Kriminalität",
        NewsCategory.Domestic => "Innenpolitik",
        NewsCategory.Education => "Bildung",
        NewsCategory.Entertainment => "Unterhaltung",
        NewsCategory.Environment => "Umwelt",
        NewsCategory.Food => "Essen und Trinken",
        NewsCategory.Health => "Gesundheit",
        NewsCategory.Lifestyle => "Lifestyle",
        NewsCategory.Politics => "Politik",
        NewsCategory.Science => "Wissenschaft",
        NewsCategory.Sports => "Sport",
        NewsCategory.Technology => "Technologie",
        NewsCategory.Tourism => "Tourismus",
        NewsCategory.World => "Weltgeschehen",
        _ => GENERAL_TOPIC
    };
}

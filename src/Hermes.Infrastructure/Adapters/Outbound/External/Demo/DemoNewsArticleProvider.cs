using Hermes.Application.DTOs.NewsArticle;
using Hermes.Application.Ports.Outbound.External;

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

    /// <inheritdoc />
    public Task<IReadOnlyList<NewsArticle>> GetLatestAsync(NewsArticleQueryDto query, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(query);

        string[] categories = [.. query.Categories ?? []];
        string[] topics = GetTopics(query.KeywordsQuery, categories);

        // Uses every topic once before using the next format, because a newsletter only contains the first five articles.
        List<NewsArticle> articles = [];
        for (int i = 0; i < Math.Min(MAX_ARTICLES, topics.Length * _formats.Length); i++)
        {
            articles.Add(new NewsArticle(
                ArticleId: $"demo-{i + 1}",
                Link: null,
                Title: $"Demo: {_formats[i / topics.Length]} zum Thema „{topics[i % topics.Length]}“",
                Description: DESCRIPTION,
                Category: categories.Length > 0 ? [categories[i % categories.Length]] : null,
                ImageUrl: null,
                IsDemo: true));
        }

        return Task.FromResult<IReadOnlyList<NewsArticle>>(articles);
    }

    /// <summary>
    /// Returns the keywords of the search. If there are none, it returns the German names of the categories or a general topic.
    /// </summary>
    private static string[] GetTopics(string? keywordsQuery, string[] categories)
    {
        string[] keywords = (keywordsQuery ?? string.Empty).Split(" OR ", StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        string[] topics = [.. (keywords.Length > 0 ? keywords : categories.Select(GetGermanName)).Distinct(StringComparer.OrdinalIgnoreCase)];
        return topics.Length > 0 ? topics : [GENERAL_TOPIC];
    }

    private static string GetGermanName(string category) => category switch
    {
        "breaking" => "Eilmeldungen",
        "business" => "Wirtschaft",
        "crime" => "Kriminalität",
        "domestic" => "Innenpolitik",
        "education" => "Bildung",
        "entertainment" => "Unterhaltung",
        "environment" => "Umwelt",
        "food" => "Essen und Trinken",
        "health" => "Gesundheit",
        "lifestyle" => "Lifestyle",
        "politics" => "Politik",
        "science" => "Wissenschaft",
        "sports" => "Sport",
        "technology" => "Technologie",
        "tourism" => "Tourismus",
        "world" => "Weltgeschehen",
        _ => GENERAL_TOPIC
    };
}

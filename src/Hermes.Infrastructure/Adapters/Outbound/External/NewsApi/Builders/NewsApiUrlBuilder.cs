using Hermes.Application.DTOs.NewsArticle;
using Hermes.Application.Ports.Outbound.External;

namespace Hermes.Infrastructure.Adapters.Outbound.External.NewsApi.Builders;

/// <summary>
/// Builds the URLs for NewsAPI.org. The two endpoints support different filters:
/// <list type="bullet">
/// <item><c>/v2/top-headlines</c> can filter by category. According to its documentation, the US is its only country, and it
/// has no language filter. It is therefore only used for English.</item>
/// <item><c>/v2/everything</c> needs a keyword and can filter by language, but not by category or country. For countries
/// other than the US, their main language is used instead.</item>
/// </list>
/// NewsAPI only accepts one value per filter, so the first supported one is used. A selected language takes precedence over
/// the language of a country.
/// </summary>
public static class NewsApiUrlBuilder
{
    private const string TOP_HEADLINES = "https://newsapi.org/v2/top-headlines";
    private const string EVERYTHING = "https://newsapi.org/v2/everything";
    private const string UNITED_STATES = "us";
    private const string ENGLISH = "en";

    /// <summary>NewsAPI's limit for all keywords together. Escaped characters count too, so the limit is never exceeded.</summary>
    private const int MAX_KEYWORDS_LENGTH = 500;

    /// <summary>
    /// Builds the URL for a query. It does not contain the API key, because URLs can end up in logs.
    /// </summary>
    /// <param name="query">The query.</param>
    /// <returns>Whether NewsAPI supports the query, and the URL if it does.</returns>
    public static (NewsQuerySupport Support, string? Url) Build(NewsArticleQueryDto query)
    {
        ArgumentNullException.ThrowIfNull(query);

        bool isUnitedStates = query.Countries.Contains(UNITED_STATES);
        string? language = null;
        if (query.Languages.Count > 0 || (query.Countries.Count > 0 && !isUnitedStates))
        {
            language = query.Languages.Count > 0
                ? query.Languages.Select(GetLanguage).FirstOrDefault(code => code is not null)
                : query.Countries.Select(GetMainLanguage).FirstOrDefault(code => code is not null);
            if (language is null)
                return (NewsQuerySupport.UnsupportedFilter, null);
        }

        string keywords = CombineKeywords(query.Keywords);
        string? category = query.Categories.Select(GetCategory).FirstOrDefault();

        bool canUseHeadlines = language is null or ENGLISH && (isUnitedStates || query.Countries.Count == 0);
        if (canUseHeadlines && (isUnitedStates || category is not null))
        {
            return (NewsQuerySupport.Supported, BuildUrl(
                TOP_HEADLINES, ("country", isUnitedStates ? UNITED_STATES : null), ("category", category), ("q", keywords)));
        }

        return keywords.Length > 0
            ? (NewsQuerySupport.Supported, BuildUrl(EVERYTHING, ("q", keywords), ("language", language), ("sortBy", "publishedAt")))
            : (NewsQuerySupport.KeywordRequired, null);
    }

    private static string BuildUrl(string endpoint, params (string Name, string? Value)[] parameters)
    {
        IEnumerable<string> filters = parameters
            .Where(parameter => !string.IsNullOrEmpty(parameter.Value))
            .Select(parameter => $"{parameter.Name}={Uri.EscapeDataString(parameter.Value!)}");
        return $"{endpoint}?{string.Join('&', filters)}&pageSize=30";
    }

    /// <summary>
    /// Combines the keywords with OR. Quotes keep words together, and NewsAPI does not treat special characters in quotes as
    /// part of its search syntax. Keywords that would exceed the limit are left out.
    /// </summary>
    private static string CombineKeywords(IEnumerable<string> keywords)
    {
        string combined = string.Empty;
        foreach (string keyword in keywords.Select(keyword => keyword.Replace("\"", string.Empty).Trim()).Where(keyword => keyword.Length > 0))
        {
            bool isPlainWord = keyword.All(char.IsLetterOrDigit) && keyword is not ("AND" or "OR" or "NOT");
            string term = isPlainWord ? keyword : $"\"{keyword}\"";
            string extended = combined.Length == 0 ? term : $"{combined} OR {term}";
            if (Uri.EscapeDataString(extended).Length <= MAX_KEYWORDS_LENGTH)
                combined = extended;
        }

        return combined;
    }

    /// <summary>
    /// Returns the NewsAPI category. NewsAPI only has seven, so all others use "general".
    /// </summary>
    private static string GetCategory(string category) =>
        category is "business" or "entertainment" or "health" or "science" or "sports" or "technology" ? category : "general";

    /// <summary>
    /// Returns NewsAPI's code for a language, or null if it does not support the language.
    /// </summary>
    private static string? GetLanguage(string language) => language switch
    {
        "ar" or "de" or "en" or "es" or "fr" or "he" or "it" or "nl" or "no" or "pt" or "ru" or "sv" or "zh" => language,
        "ur" => "ud",
        _ => null
    };

    /// <summary>
    /// Returns NewsAPI's code for the main language of a country. It is null if NewsAPI does not support that language or
    /// if there is no clear main language, e.g. in Belgium.
    /// </summary>
    private static string? GetMainLanguage(string country) => country switch
    {
        "at" or "ch" or "de" or "li" => "de",
        "au" or "ca" or "gb" or "ie" or "in" or "mt" or "ng" or "nz" or "ph" or "sg" or "za" => ENGLISH,
        "ar" or "cl" or "co" or "es" or "mx" => "es",
        "fr" or "mc" => "fr",
        "it" or "sm" or "va" => "it",
        "ae" or "eg" or "sa" => "ar",
        "br" or "pt" => "pt",
        "by" or "ru" => "ru",
        "cn" or "tw" => "zh",
        "il" => "he",
        "nl" => "nl",
        "no" => "no",
        "pk" => "ud",
        "se" => "sv",
        _ => null
    };
}

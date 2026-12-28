namespace Hermes.Infrastructure.Adapters.Outbound.External.NewsApi.Builders;

/// <summary>
/// Builds the URLs for NewsAPI.org. The two endpoints support different filters:
/// <list type="bullet">
/// <item><c>/v2/top-headlines</c> can filter by category. According to its documentation, the US is its only country, and it
/// has no language filter. It is therefore only used for English.</item>
/// <item><c>/v2/everything</c> needs a keyword and can filter by language, but not by category or country. For countries
/// other than the US, their main language is used instead.</item>
/// </list>
/// The latest news in German or English need no other filter. In English, these are the headlines of the US. In German, there
/// are no headlines, but <c>/v2/everything</c> accepts a list of websites instead of a keyword.
/// NewsAPI only accepts one value per filter, so the first supported one is used. A selected language takes precedence over
/// the language of a country.
/// </summary>
public static class NewsApiUrlBuilder
{
    private const string TOP_HEADLINES = "https://newsapi.org/v2/top-headlines";
    private const string EVERYTHING = "https://newsapi.org/v2/everything";

    /// <summary>The value of the parameter <c>country</c> for the US, the only country of the headlines.</summary>
    private const string UNITED_STATES = "us";

    /// <summary>The websites with the latest news in German. They publish all day and cover all topics.</summary>
    private const string GERMAN_NEWS_SITES = "tagesschau.de,spiegel.de,zeit.de,n-tv.de,welt.de";

    /// <summary>NewsAPI's limit for all keywords together. Escaped characters count too, so the limit is never exceeded.</summary>
    private const int MAX_KEYWORDS_LENGTH = 500;

    /// <summary>The number of articles per request. A newsletter only uses the first ones that are not duplicates.</summary>
    private const int PAGE_SIZE = 30;

    /// <summary>
    /// Builds the URL for a query. It does not contain the API key, because URLs can end up in logs.
    /// </summary>
    /// <param name="query">The query.</param>
    /// <returns>Whether NewsAPI supports the query, and the URL if it does.</returns>
    public static (NewsQuerySupport Support, string? Url) Build(NewsArticleQueryDto query)
    {
        ArgumentNullException.ThrowIfNull(query);

        bool isUnitedStates = query.Countries.Contains(Country.USA);
        NewsApiLanguage? language = null;
        if (query.Languages.Count > 0 || (query.Countries.Count > 0 && !isUnitedStates))
        {
            language = query.Languages.Count > 0
                ? query.Languages.Select(NewsApiFilterMapper.ToNewsApi).FirstOrDefault(supported => supported is not null)
                : query.Countries.Select(NewsApiFilterMapper.GetMainLanguage).FirstOrDefault(supported => supported is not null);
            if (language is null)
                return (NewsQuerySupport.UnsupportedFilter, null);
        }

        if (query.IsLatestNews && BuildLatestNewsUrl(language) is { } latestNewsUrl)
            return (NewsQuerySupport.Supported, latestNewsUrl);

        string keywords = CombineKeywords(query.Keywords);
        NewsApiCategory? category = query.Categories.Count > 0 ? NewsApiFilterMapper.ToNewsApi(query.Categories[0]) : null;

        bool canUseHeadlines = language is null or NewsApiLanguage.En && (isUnitedStates || query.Countries.Count == 0);
        if (canUseHeadlines && (isUnitedStates || category is not null))
        {
            return (NewsQuerySupport.Supported, BuildUrl(
                TOP_HEADLINES,
                ("country", isUnitedStates ? UNITED_STATES : null),
                ("category", category is { } value ? NewsApiFilterMapper.ToParameter(value) : null),
                ("q", keywords)));
        }

        return keywords.Length > 0
            ? (NewsQuerySupport.Supported, BuildUrl(
                EVERYTHING,
                ("q", keywords),
                ("language", language is { } code ? NewsApiFilterMapper.ToParameter(code) : null),
                ("sortBy", "publishedAt")))
            : (NewsQuerySupport.KeywordRequired, null);
    }

    private static string? BuildLatestNewsUrl(NewsApiLanguage? language) => language switch
    {
        NewsApiLanguage.En => BuildUrl(TOP_HEADLINES, ("country", UNITED_STATES)),
        NewsApiLanguage.De => BuildUrl(
            EVERYTHING,
            ("domains", GERMAN_NEWS_SITES),
            ("language", NewsApiFilterMapper.ToParameter(NewsApiLanguage.De)),
            ("sortBy", "publishedAt")),
        _ => null
    };

    private static string BuildUrl(string endpoint, params (string Name, string? Value)[] parameters)
    {
        IEnumerable<string> filters = parameters
            .Append((Name: "pageSize", Value: PAGE_SIZE.ToString(CultureInfo.InvariantCulture)))
            .Where(parameter => !string.IsNullOrEmpty(parameter.Value))
            .Select(parameter => $"{parameter.Name}={Uri.EscapeDataString(parameter.Value!)}");
        return $"{endpoint}?{string.Join('&', filters)}";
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
}

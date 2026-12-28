namespace Hermes.Application.Services.Newsletter;

/// <summary>
/// Chooses the articles of a newsletter.
/// </summary>
public static class NewsletterArticleSelector
{
    /// <summary>The most articles in one newsletter.</summary>
    public const int MAX_ARTICLES_IN_NEWSLETTER = 5;

    /// <summary>The longest text of an article, including "...".</summary>
    public const int MAX_ARTICLE_TEXT_LENGTH = 150;

    private const int MIN_TITLE_LENGTH_FOR_DEDUP = 25;

    private static readonly HashSet<string> _ignoredQueryParams = new(StringComparer.OrdinalIgnoreCase)
    {
        "utm_source", "utm_medium", "utm_campaign", "utm_term", "utm_content",
        "fbclid", "gclid", "ref", "source", "ncid", "ocid", "cmpid"
    };

    private static readonly Regex _punctuationRegex = new(@"[^\w\s]", RegexOptions.Compiled);
    private static readonly Regex _whitespaceRegex = new(@"\s+", RegexOptions.Compiled);

    /// <summary>
    /// Chooses the articles of a newsletter: without duplicates, at most <see cref="MAX_ARTICLES_IN_NEWSLETTER"/>, and with
    /// shortened texts. The preview uses this, too, so it shows exactly what would be sent.
    /// </summary>
    /// <param name="articles">All articles from the news API, newest first.</param>
    /// <returns>The articles of the newsletter.</returns>
    public static NewsletterSelection Select(IEnumerable<NewsArticle> articles)
    {
        List<NewsArticle> chosen = [.. Deduplicate(articles).Take(MAX_ARTICLES_IN_NEWSLETTER)];
        return new NewsletterSelection(
            [
                .. chosen.Select(article => new NewsletterArticleItemDto(
                    Category: article.IsDemo ? "Demo" : article.Category?.FirstOrDefault() ?? "News",
                    Title: article.Title ?? string.Empty,
                    Content: TruncatePlainText(article.Description, MAX_ARTICLE_TEXT_LENGTH),
                    Url: article.Link ?? string.Empty,
                    ImageUrl: article.ImageUrl ?? string.Empty))
            ],
            chosen.Any(article => article.IsDemo));
    }

    /// <summary>
    /// Removes articles with the same address or, on the same website, the same title. Short titles are not compared, because
    /// different articles can have the same one, e.g. "Live-Ticker".
    /// </summary>
    /// <param name="articles">All articles.</param>
    /// <returns>The remaining articles in the same order.</returns>
    public static IReadOnlyList<NewsArticle> Deduplicate(IEnumerable<NewsArticle> articles)
    {
        List<NewsArticle> result = [];
        HashSet<string> seenUrls = new(StringComparer.OrdinalIgnoreCase);
        HashSet<string> seenTitles = [];

        foreach (NewsArticle article in articles)
        {
            // Made-up articles have no link.
            string url = NormalizeUrl(article.Link);
            if (url.Length > 0 && !seenUrls.Add(url))
                continue;

            string title = NormalizeTitle(article.Title);
            if (title.Length >= MIN_TITLE_LENGTH_FOR_DEDUP && !seenTitles.Add($"{GetWebsite(article.Link)} {title}"))
                continue;

            result.Add(article);
        }

        return result;
    }

    /// <summary>
    /// Removes everything from an address that does not change its meaning, e.g. tracking parameters.
    /// </summary>
    /// <param name="rawUrl">The address.</param>
    /// <returns>The address for comparing it with others, or an empty text.</returns>
    public static string NormalizeUrl(string? rawUrl)
    {
        if (string.IsNullOrWhiteSpace(rawUrl))
            return string.Empty;

        if (!Uri.TryCreate(rawUrl.Trim(), UriKind.Absolute, out Uri? url))
            return rawUrl.Trim().TrimEnd('/');

        // Some parameters have no name, e.g. "?12345". They are important, because they can be the ID of the article.
        NameValueCollection parameters = HttpUtility.ParseQueryString(url.Query);
        IEnumerable<string> importantParameters =
            from name in parameters.AllKeys
            from value in parameters.GetValues(name)!
            where !_ignoredQueryParams.Contains(name ?? value)
            let parameter = name is null ? Uri.EscapeDataString(value) : $"{Uri.EscapeDataString(name)}={Uri.EscapeDataString(value)}"
            select parameter;

        string query = string.Join('&', importantParameters.Order(StringComparer.Ordinal));
        return $"{url.Scheme}://{GetWebsite(rawUrl)}/{url.AbsolutePath.Trim('/')}{(query.Length > 0 ? "?" : "")}{query}";
    }

    /// <summary>
    /// Normalizes a headline title by lowercasing, stripping punctuation, and collapsing multiple whitespaces.
    /// </summary>
    /// <param name="rawTitle">The raw headline string.</param>
    /// <returns>A normalized headline string.</returns>
    public static string NormalizeTitle(string? rawTitle)
    {
        if (string.IsNullOrWhiteSpace(rawTitle))
            return string.Empty;

        string withoutPunctuation = _punctuationRegex.Replace(rawTitle.ToLowerInvariant(), " ");
        return _whitespaceRegex.Replace(withoutPunctuation, " ").Trim();
    }

    /// <summary>
    /// Returns the name of a website without "www.", or an empty text if there is no valid address.
    /// </summary>
    private static string GetWebsite(string? rawUrl)
    {
        if (!Uri.TryCreate(rawUrl?.Trim(), UriKind.Absolute, out Uri? url))
            return string.Empty;

        return url.Host.StartsWith("www.", StringComparison.Ordinal) ? url.Host[4..] : url.Host;
    }

    /// <summary>
    /// Truncates plain text content to the specified maximum length and appends an ellipsis suffix. Emojis have two
    /// characters and are never cut in half, because mails would then contain a broken character.
    /// </summary>
    /// <param name="value">The raw string to truncate.</param>
    /// <param name="maxLength">The maximum allowed character length.</param>
    /// <param name="suffix">The suffix to append upon truncation.</param>
    /// <returns>A truncated string or empty string if null.</returns>
    private static string TruncatePlainText(string? value, int maxLength, string suffix = "...")
    {
        if (string.IsNullOrEmpty(value))
            return string.Empty;
        if (value.Length <= maxLength)
            return value;

        int length = maxLength - suffix.Length;
        if (char.IsHighSurrogate(value[length - 1]))
            length--;
        return string.Concat(value.AsSpan(0, length), suffix);
    }
}

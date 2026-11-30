using System.Collections.Specialized;
using System.Globalization;
using System.Text.RegularExpressions;
using System.Web;
using FluentResults;
using Hermes.Application.Constants;
using Hermes.Application.DTOs.Email;
using Hermes.Application.DTOs.NewsArticle;
using Hermes.Application.Options.External;
using Hermes.Application.Options.Newsletter;
using Hermes.Application.Ports.Inbound;
using Hermes.Domain.Entities;
using Hermes.Domain.ValueObjects;
using Hermes.Application.Ports.Outbound.Persistence;
using Hermes.Application.Ports.Outbound.Notifications;
using Hermes.Application.Ports.Outbound.Security;
using Microsoft.Extensions.Options;

namespace Hermes.Application.Services.Newsletter;

/// <summary>
/// Service responsible for composing, deduplicating, and delivering personalized news digest emails to subscribers.
/// Only delivers to verified addresses, and every mail contains a signed unsubscribe link.
/// Follows ISP by depending on <see cref="IUserStore"/> for user profile lookup.
/// </summary>
public sealed class NewsletterDigestService(
    IUserStore users,
    INewsletterSubscriptionStore newsletterSubscriptions,
    IArticleFetchingService articleFetchingService,
    IEmailProvider emailSender,
    INewsletterHtmlService newsletterRenderer,
    IUnsubscribeTokenProvider unsubscribeTokens,
    IOptions<HermesSiteUrlsOptions> siteUrls,
    IOptions<NewsletterOptions> newsletterOptions,
    TimeProvider timeProvider) : INewsletterDigestService
{
    private const int MAX_ARTICLES_IN_NEWSLETTER = 5;
    private const int MIN_TITLE_LENGTH_FOR_DEDUP = 25;
    private readonly CultureInfo _digestCulture = new("de-DE");

    private static readonly HashSet<string> IgnoredQueryParams = new(StringComparer.OrdinalIgnoreCase)
    {
        "utm_source", "utm_medium", "utm_campaign", "utm_term", "utm_content",
        "fbclid", "gclid", "ref", "source", "ncid", "ocid", "cmpid"
    };

    private static readonly Regex PunctuationRegex = new(@"[^\w\s]", RegexOptions.Compiled);
    private static readonly Regex WhitespaceRegex = new(@"\s+", RegexOptions.Compiled);

    /// <summary>
    /// Fetches matching news articles for a user subscription, deduplicates entries across URLs and specific titles, renders HTML markup, and sends the digest email.
    /// </summary>
    /// <param name="userId">The unique identifier of the recipient user.</param>
    /// <param name="newsId">The unique identifier of the newsletter subscription.</param>
    /// <param name="digestSlotStartUtc">The UTC schedule slot timestamp.</param>
    /// <param name="cancellationToken">A token to observe while waiting for the async operation to complete.</param>
    /// <returns>A Result containing true if an email was sent, or false if skipped.</returns>
    public async Task<Result<bool>> SendAsync(UserId userId, NewsletterId newsId, DateTime digestSlotStartUtc, CancellationToken cancellationToken = default)
    {
        if (userId.Value <= 0)
            return Result.Fail("User ID must be positive.");
        if (newsId.Value <= 0)
            return Result.Fail("News ID must be positive.");

        User? user = await users.GetUserEntityByIdAsync(userId, cancellationToken).ConfigureAwait(false);
        if (user is null || string.IsNullOrWhiteSpace(user.Email.Value))
            return Result.Ok(false);

        // The scheduler already skips unverified users. This check also covers an address that changed after the job was
        // queued, and runs before the news API call so it does not use up the shared quota.
        if (!user.IsEmailVerified)
            return Result.Ok(false);

        NewsletterSubscription? subscription = await newsletterSubscriptions.GetNewsByIdAsync(userId, newsId, cancellationToken).ConfigureAwait(false);
        if (subscription is null || !subscription.IsEnabled)
            return Result.Ok(false);

        IReadOnlyList<NewsArticle> articles = await articleFetchingService.FetchArticlesForSubscriptionAsync(subscription, cancellationToken).ConfigureAwait(false);
        if (articles.Count == 0)
            return Result.Ok(false);

        IReadOnlyList<NewsArticle> deduplicatedArticles = DeduplicateArticles(articles);

        DateTime localTime = TimeZoneInfo.ConvertTimeFromUtc(timeProvider.GetUtcNow().UtcDateTime, newsletterOptions.Value.GetTimeZone());

        // Made-up articles are marked in the subject and in each article.
        string demoPrefix = deduplicatedArticles.Any(a => a.IsDemo) ? "[Demo] " : string.Empty;
        string? subject = $"{demoPrefix}Hermes Newsletter (#{newsId.Value}) — {localTime.ToString("d", _digestCulture)}";

        List<NewsletterArticleItemDto> articleItems = deduplicatedArticles
            .Take(MAX_ARTICLES_IN_NEWSLETTER)
            .Select(a => new NewsletterArticleItemDto(
                Category: a.IsDemo ? "Demo" : a.Category?.FirstOrDefault() ?? "News",
                Title: a.Title ?? string.Empty,
                Content: TruncatePlainText(a.Description, 150),
                Url: a.Link ?? string.Empty,
                ImageUrl: a.ImageUrl ?? string.Empty))
            .ToList();

        string unsubscribeUrl = BuildUnsubscribeUrl(userId, newsId);
        string settingsUrl = $"{siteUrls.Value.PublicBaseUrl.TrimEnd('/')}/{NewsletterLinkConstants.SETTINGS_PATH}";

        NewsletterRenderRequestDto renderRequest = new(user.Name, localTime, articleItems, unsubscribeUrl, settingsUrl);
        string body = await newsletterRenderer
            .RenderNewsletterAsync(renderRequest, cancellationToken)
            .ConfigureAwait(false);

        await emailSender.SendAsync(
            new EmailMessageDto(
                new EmailRecipientDto(user.Email!.Value.Trim(), string.IsNullOrWhiteSpace(user.Name) ? null : user.Name),
                subject,
                body,
                OneClickUnsubscribeUrl: unsubscribeUrl),
            cancellationToken).ConfigureAwait(false);

        return Result.Ok(true);
    }

    /// <summary>
    /// Builds the signed link that unsubscribes exactly this user from exactly this newsletter.
    /// </summary>
    /// <param name="userId">The recipient user ID.</param>
    /// <param name="newsId">The newsletter subscription ID.</param>
    /// <returns>The absolute URL of the unsubscribe page.</returns>
    private string BuildUnsubscribeUrl(UserId userId, NewsletterId newsId)
    {
        string token = Uri.EscapeDataString(unsubscribeTokens.CreateToken(userId, newsId));
        return $"{siteUrls.Value.ApiBaseUrl.TrimEnd('/')}/{NewsletterLinkConstants.UNSUBSCRIBE_PATH}?{NewsletterLinkConstants.UNSUBSCRIBE_TOKEN_PARAMETER}={token}";
    }

    /// <summary>
    /// Removes articles with the same address or, on the same website, the same title. Short titles are not compared, because
    /// different articles can have the same one, e.g. "Live-Ticker".
    /// </summary>
    /// <param name="articles">All articles.</param>
    /// <returns>The remaining articles in the same order.</returns>
    public static IReadOnlyList<NewsArticle> DeduplicateArticles(IEnumerable<NewsArticle> articles)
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

        // Some parameters have no name, e.g. "?12345". They are important, because they can be the ID of the article (L36).
        NameValueCollection parameters = HttpUtility.ParseQueryString(url.Query);
        IEnumerable<string> importantParameters =
            from name in parameters.AllKeys
            from value in parameters.GetValues(name)!
            where !IgnoredQueryParams.Contains(name ?? value)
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

        string withoutPunctuation = PunctuationRegex.Replace(rawTitle.ToLowerInvariant(), " ");
        return WhitespaceRegex.Replace(withoutPunctuation, " ").Trim();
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
    /// characters and are never cut in half, because mails would then contain a broken character (L36).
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

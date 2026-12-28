namespace Hermes.Application.Services.Newsletter;

/// <summary>
/// Creates newsletters and sends them. <see cref="NewsletterArticleSelector"/> chooses the articles.
/// Only delivers to verified addresses, and every mail contains a signed unsubscribe link.
/// Follows ISP by depending on <see cref="IUserStore"/> for user profile lookup.
/// </summary>
public sealed class NewsletterDigestService(
    IUserStore users,
    INewsletterSubscriptionStore newsletterSubscriptions,
    IArticleFetchingService articleFetchingService,
    IEmailProvider emailSender,
    INewsletterRenderer newsletterRenderer,
    IUnsubscribeTokenProvider unsubscribeTokens,
    IOptions<HermesSiteUrlsOptions> siteUrls,
    IOptions<NewsletterOptions> newsletterOptions,
    TimeProvider timeProvider) : INewsletterDigestService
{
    private static readonly CultureInfo _digestCulture = new("de-DE");

    /// <summary>
    /// Fetches matching news articles for a user subscription, deduplicates entries across URLs and specific titles, renders the digest email, and sends it.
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

        User? user = await users.GetUserEntityByIdAsync(userId, cancellationToken);
        if (user is null || string.IsNullOrWhiteSpace(user.Email.Value))
            return Result.Ok(false);

        // The scheduler already skips unverified users. This check also covers an address that changed after the job was
        // queued, and runs before the news API call so it does not use up the shared quota.
        if (!user.IsEmailVerified)
            return Result.Ok(false);

        NewsletterSubscription? subscription = await newsletterSubscriptions.GetNewsByIdAsync(userId, newsId, cancellationToken);
        if (subscription is null || !subscription.IsEnabled)
            return Result.Ok(false);

        IReadOnlyList<NewsArticle> articles = await articleFetchingService.FetchArticlesForSubscriptionAsync(subscription, cancellationToken);
        if (articles.Count == 0)
            return Result.Ok(false);

        NewsletterSelection selection = NewsletterArticleSelector.Select(articles);
        DateTime localTime = TimeZoneInfo.ConvertTimeFromUtc(
            timeProvider.GetUtcNow().UtcDateTime, UserTimeZone.Resolve(user.TimeZoneId, newsletterOptions.Value.GetTimeZone()));
        string subject = CreateSubject(newsId, localTime, selection.HasMadeUpArticles);
        IReadOnlyList<NewsletterArticleItemDto> articleItems = selection.Articles;

        string unsubscribeUrl = BuildUnsubscribeUrl(userId, newsId);
        string settingsUrl = $"{siteUrls.Value.PublicBaseUrl.TrimEnd('/')}{WebsitePathConstants.NEWS_SETTINGS}";

        NewsletterRenderRequestDto renderRequest = new(user.Name, localTime, articleItems, unsubscribeUrl, settingsUrl);
        EmailBodyDto body = newsletterRenderer.Render(renderRequest);

        await emailSender.SendAsync(
            new EmailMessageDto(
                new EmailRecipientDto(user.Email!.Value.Trim(), string.IsNullOrWhiteSpace(user.Name) ? null : user.Name),
                subject,
                body,
                OneClickUnsubscribeUrl: unsubscribeUrl),
            cancellationToken);

        return Result.Ok(true);
    }

    /// <summary>
    /// Creates the subject. Made-up articles are marked in the subject and in each article.
    /// </summary>
    /// <param name="newsId">The newsletter.</param>
    /// <param name="localTime">The time of sending in the time zone of the user.</param>
    /// <param name="hasMadeUpArticles">Whether the newsletter contains made-up articles.</param>
    /// <returns>The subject.</returns>
    public static string CreateSubject(NewsletterId newsId, DateTime localTime, bool hasMadeUpArticles) =>
        $"{(hasMadeUpArticles ? "[Demo] " : string.Empty)}Hermes Newsletter (#{newsId.Value}) — {localTime.ToString("d", _digestCulture)}";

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
}

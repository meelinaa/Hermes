namespace Hermes.Application.Services.Newsletter;

/// <summary>
/// Fetches articles for newsletters and live searches. Both share the daily limit of the news API, and every request
/// counts towards it. In demo mode, the articles are made up, so there is no API key, daily limit, or cache.
/// </summary>
public sealed class ArticleFetchingService(
    INewsArticleProvider newsArticleProvider,
    INewsApiUsageStore usage,
    INewsPreviewCache previewCache,
    IOptions<NewsApiOptions> newsApiOptions,
    TimeProvider timeProvider,
    ILogger<ArticleFetchingService> logger) : IArticleFetchingService
{
    /// <inheritdoc />
    public async Task<IReadOnlyList<NewsArticle>> FetchArticlesForSubscriptionAsync(NewsletterSubscription subscription, CancellationToken cancellationToken = default)
    {
        NewsApiOptions options = newsApiOptions.Value;
        if (!options.DemoMode && string.IsNullOrWhiteSpace(options.Key))
            throw new InvalidOperationException("Configure NewsApi:Key or turn on NewsApi:DemoMode.");

        // Active subscriptions are checked when they are saved, but older ones were not.
        NewsArticleQueryDto query = NewsArticleQueryMapper.FromSubscription(subscription);
        NewsQuerySupport support = newsArticleProvider.GetSupport(query);
        if (support != NewsQuerySupport.Supported)
        {
            logger.LogNewsletterQueryNotSupported(subscription.Id.Value, support);
            return [];
        }

        if (!options.DemoMode
            && !await usage.TryReserveRequestAsync(TodayUtc(), [NewsApiUsageLimit.Total(options.MaxDailyRequests)], cancellationToken))
            throw new DailyQuotaExceededException($"The daily limit of {options.MaxDailyRequests} requests to the news API is reached.");

        return await newsArticleProvider.GetLatestAsync(query, cancellationToken);
    }

    /// <inheritdoc />
    public Task<Result<IReadOnlyList<NewsArticle>>> FetchPreviewArticlesAsync(
        UserId userId,
        NewsPreviewRequestDto request,
        CancellationToken cancellationToken = default) =>
        FetchPreviewArticlesAsync(userId, NewsArticleQueryMapper.FromRequest(request), cancellationToken);

    /// <inheritdoc />
    public Task<Result<IReadOnlyList<NewsArticle>>> FetchNewsletterPreviewArticlesAsync(
        UserId userId,
        NewsletterSubscription subscription,
        CancellationToken cancellationToken = default) =>
        FetchPreviewArticlesAsync(userId, NewsArticleQueryMapper.FromSubscription(subscription), cancellationToken);

    private async Task<Result<IReadOnlyList<NewsArticle>>> FetchPreviewArticlesAsync(
        UserId userId,
        NewsArticleQueryDto query,
        CancellationToken cancellationToken)
    {
        if (newsArticleProvider.GetSupport(query).ToError() is { } error)
            return Result.Fail(error);

        NewsApiOptions options = newsApiOptions.Value;
        if (options.DemoMode)
            return Result.Ok(await newsArticleProvider.GetLatestAsync(query, cancellationToken));

        if (string.IsNullOrWhiteSpace(options.Key))
        {
            logger.LogNewsApiKeyMissing();
            return Result.Fail(new NewsSearchUnavailableError());
        }

        string cacheKey = CreateCacheKey(query);
        IReadOnlyList<NewsArticle>? articles = previewCache.Get(cacheKey);
        if (articles is not null)
            return Result.Ok(articles);

        // Everybody shares the result, and there are only a few languages. Several languages would be a way around the limit.
        bool isSharedNews = query is { IsLatestNews: true, Languages.Count: 1 };
        if (!await TryReservePreviewRequestAsync(isSharedNews ? null : userId, cancellationToken))
            return Result.Fail(new NewsPreviewLimitReachedError(GetTimeUntilNextDayUtc()));

        try
        {
            articles = await newsArticleProvider.GetLatestAsync(query, cancellationToken);
        }
        catch (Exception exception) when (exception is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            // The condition leaves out requests that the caller canceled. A timeout of the news API can throw the same type.
            logger.LogNewsSearchFailed(exception);
            return Result.Fail(new NewsSearchUnavailableError());
        }

        int cacheMinutes = isSharedNews ? options.LatestNewsCacheMinutes : options.PreviewCacheMinutes;
        if (cacheMinutes > 0)
            previewCache.Set(cacheKey, articles, TimeSpan.FromMinutes(cacheMinutes));

        return Result.Ok(articles);
    }

    /// <summary>
    /// Counts a live search. The limit for all live searches keeps some requests free for newsletters, even if someone
    /// uses several accounts.
    /// </summary>
    /// <param name="userId">The user whose limit the search counts towards, or null for news that all users share.</param>
    /// <param name="cancellationToken">Cancels the operation.</param>
    private Task<bool> TryReservePreviewRequestAsync(UserId? userId, CancellationToken cancellationToken)
    {
        NewsApiOptions options = newsApiOptions.Value;
        List<NewsApiUsageLimit> limits =
        [
            NewsApiUsageLimit.Previews(options.MaxDailyPreviewRequests),
            NewsApiUsageLimit.Total(options.MaxDailyRequests)
        ];
        if (userId is { } user)
            limits.Insert(0, NewsApiUsageLimit.PreviewsOfUser(user, options.MaxDailyPreviewRequestsPerUser));

        return usage.TryReserveRequestAsync(TodayUtc(), limits, cancellationToken);
    }

    private DateOnly TodayUtc() => DateOnly.FromDateTime(timeProvider.GetUtcNow().UtcDateTime);

    private TimeSpan GetTimeUntilNextDayUtc()
    {
        DateTime now = timeProvider.GetUtcNow().UtcDateTime;
        return now.Date.AddDays(1) - now;
    }

    /// <summary>
    /// Creates a key from all filters. Their order matters, because the news API only uses the first supported value of each.
    /// Keywords come last, because no other filter can contain a separator. They cannot contain a comma themselves.
    /// </summary>
    private static string CreateCacheKey(NewsArticleQueryDto query) =>
        string.Join('|',
            string.Join(',', query.Countries),
            string.Join(',', query.Languages),
            string.Join(',', query.Categories),
            string.Join(',', query.Keywords));
}

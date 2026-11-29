using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using FluentResults;
using Hermes.Application.DTOs.NewsArticle;
using Hermes.Application.Errors;
using Hermes.Application.Logging;
using Hermes.Application.Options.External;
using Hermes.Domain.Entities;
using Hermes.Domain.Enums;
using Hermes.Domain.Exceptions;
using Hermes.Domain.ValueObjects;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Hermes.Application.Mapping;
using Hermes.Application.Ports.Inbound;
using Hermes.Application.Ports.Outbound.External;
using Hermes.Application.Ports.Outbound.Persistence;

namespace Hermes.Application.Services.Newsletter;

/// <summary>
/// Fetches articles for newsletters and live searches. Both share the daily limit of the news API, and every request
/// counts towards it. In demo mode, the articles are made up, so there is no API key, daily limit, or cache.
/// </summary>
public sealed class ArticleFetchingService(
    INewsArticleProvider newsArticleProvider,
    INewsApiUsageStore usage,
    INewsPreviewCache previewCache,
    IOptions<NewsDataIoOptions> newsDataOptions,
    TimeProvider timeProvider,
    ILogger<ArticleFetchingService> logger) : IArticleFetchingService
{
    /// <inheritdoc />
    public async Task<IReadOnlyList<NewsArticle>> FetchArticlesForSubscriptionAsync(NewsletterSubscription subscription, CancellationToken cancellationToken = default)
    {
        NewsDataIoOptions options = newsDataOptions.Value;
        string apiKey = options.Key?.Trim() ?? string.Empty;
        if (apiKey.Length == 0 && !options.DemoMode)
            throw new InvalidOperationException("Configure NewsDataIo:Key or turn on NewsDataIo:DemoMode.");

        NewsArticleQueryDto? query = BuildArticleQuery(apiKey, subscription);
        if (query is null)
            return Array.Empty<NewsArticle>();

        if (!options.DemoMode
            && !await usage.TryReserveRequestAsync(TodayUtc(), [NewsApiUsageLimit.Total(options.MaxDailyRequests)], cancellationToken).ConfigureAwait(false))
            throw new DailyQuotaExceededException($"The daily limit of {options.MaxDailyRequests} requests to the news API is reached.");

        return await newsArticleProvider.GetLatestAsync(query, cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task<Result<IReadOnlyList<NewsArticle>>> FetchPreviewArticlesAsync(
        UserId userId,
        NewsPreviewRequestDto request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        NewsDataIoOptions options = newsDataOptions.Value;
        NewsArticleQueryDto query = BuildPreviewQuery(options.Key?.Trim() ?? string.Empty, request);

        // The news API rejects searches that have none of these. Languages alone are not enough.
        if (query is { KeywordsQuery: null, Categories: null, Countries: null })
            return Result.Fail(new NewsSearchFilterRequiredError());

        if (options.DemoMode)
            return Result.Ok(await newsArticleProvider.GetLatestAsync(query, cancellationToken).ConfigureAwait(false));

        if (query.ApiKey.Length == 0)
        {
            logger.LogNewsApiKeyMissing();
            return Result.Fail(new NewsSearchUnavailableError());
        }

        string cacheKey = CreateCacheKey(query);
        IReadOnlyList<NewsArticle>? articles = previewCache.Get(cacheKey);
        if (articles is not null)
            return Result.Ok(articles);

        if (!await TryReservePreviewRequestAsync(userId, cancellationToken).ConfigureAwait(false))
            return Result.Fail(new NewsPreviewLimitReachedError(GetTimeUntilNextDayUtc()));

        try
        {
            articles = await newsArticleProvider.GetLatestAsync(query, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            // The condition leaves out requests that the caller canceled. A timeout of the news API can throw the same type.
            logger.LogNewsSearchFailed(exception);
            return Result.Fail(new NewsSearchUnavailableError());
        }

        if (options.PreviewCacheMinutes > 0)
            previewCache.Set(cacheKey, articles, TimeSpan.FromMinutes(options.PreviewCacheMinutes));

        return Result.Ok(articles);
    }

    /// <summary>
    /// Counts a live search. The limit for all live searches keeps some requests free for newsletters, even if someone
    /// uses several accounts.
    /// </summary>
    private ValueTask<bool> TryReservePreviewRequestAsync(UserId userId, CancellationToken cancellationToken)
    {
        NewsDataIoOptions options = newsDataOptions.Value;
        return usage.TryReserveRequestAsync(
            TodayUtc(),
            [
                NewsApiUsageLimit.PreviewsOfUser(userId, options.MaxDailyPreviewRequestsPerUser),
                NewsApiUsageLimit.Previews(options.MaxDailyPreviewRequests),
                NewsApiUsageLimit.Total(options.MaxDailyRequests)
            ],
            cancellationToken);
    }

    private DateOnly TodayUtc() => DateOnly.FromDateTime(timeProvider.GetUtcNow().UtcDateTime);

    private TimeSpan GetTimeUntilNextDayUtc()
    {
        DateTime now = timeProvider.GetUtcNow().UtcDateTime;
        return now.Date.AddDays(1) - now;
    }

    /// <summary>
    /// Creates a key from all filters. Their order matters, because the news API only uses the first country and category.
    /// The keywords come last, because they are the only part that can contain the separators.
    /// </summary>
    private static string CreateCacheKey(NewsArticleQueryDto query) =>
        string.Join('|',
            string.Join(',', query.Countries ?? []),
            string.Join(',', query.Languages ?? []),
            string.Join(',', query.Categories ?? []),
            query.KeywordsQuery);

    private static NewsArticleQueryDto BuildPreviewQuery(string apiKey, NewsPreviewRequestDto request)
    {
        List<string>? countries = request.Countries is { Count: > 0 }
            ? request.Countries.Select(CountryIsoCodeMapper.ToIso3166Alpha2).ToList()
            : null;
        List<string>? languages = request.Languages is { Count: > 0 }
            ? request.Languages.Select(LanguageIsoCodeMapper.ToIso639Code).ToList()
            : null;
        List<string>? categories = request.Categories is { Count: > 0 }
            ? request.Categories.Select(NewsCategoryMapper.ToApiString).ToList()
            : null;

        string? keywordsQuery = null;
        if (!string.IsNullOrWhiteSpace(request.Keywords))
        {
            string[] terms = request.Keywords.Split([',', ' ', ';'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            if (terms.Length > 0)
                keywordsQuery = string.Join(" OR ", terms);
        }

        return new NewsArticleQueryDto
        {
            ApiKey = apiKey,
            Countries = countries,
            Languages = languages,
            Categories = categories,
            KeywordsQuery = keywordsQuery
        };
    }

    private static NewsArticleQueryDto? BuildArticleQuery(string apiKey, NewsletterSubscription subscription)
    {
        List<string>? countries = subscription.Countries is { Count: > 0 }
            ? subscription.Countries.Select(CountryIsoCodeMapper.ToIso3166Alpha2).ToList()
            : null;
        List<string>? languages = subscription.Languages is { Count: > 0 }
            ? subscription.Languages.Select(LanguageIsoCodeMapper.ToIso639Code).ToList()
            : null;
        List<string>? categories = subscription.Category is { Count: > 0 }
            ? subscription.Category.Select(NewsCategoryMapper.ToApiString).ToList()
            : null;

        string? keywordsQuery = null;
        if (subscription.Keywords is { Count: > 0 })
        {
            List<string> terms = subscription.Keywords.Where(keyword => !string.IsNullOrWhiteSpace(keyword)).Select(keyword => keyword.Trim()).ToList();
            if (terms.Count > 0)
                keywordsQuery = string.Join(" OR ", terms);
        }

        if (countries is null && languages is null && categories is null && string.IsNullOrWhiteSpace(keywordsQuery))
            return null;

        return new NewsArticleQueryDto
        {
            ApiKey = apiKey,
            Countries = countries,
            Languages = languages,
            Categories = categories,
            KeywordsQuery = keywordsQuery
        };
    }
}

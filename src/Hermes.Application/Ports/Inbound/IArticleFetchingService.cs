using FluentResults;
using Hermes.Application.DTOs.NewsArticle;
using Hermes.Domain.Entities;
using Hermes.Domain.ValueObjects;

namespace Hermes.Application.Ports.Inbound;

/// <summary>
/// Service interface for fetching articles from external news providers for subscriptions and previews.
/// </summary>
public interface IArticleFetchingService
{
    /// <summary>
    /// Fetches news articles for the given newsletter subscription. The list is empty if nothing was found or if the news
    /// API cannot answer its filters.
    /// </summary>
    /// <exception cref="Hermes.Domain.Exceptions.DailyQuotaExceededException">Thrown when the daily limit of the news API is reached.</exception>
    Task<IReadOnlyList<NewsArticle>> FetchArticlesForSubscriptionAsync(NewsletterSubscription subscription, CancellationToken cancellationToken = default);

    /// <summary>
    /// Fetches news articles for real-time live preview matching arbitrary query criteria.
    /// </summary>
    /// <param name="userId">The user who searches.</param>
    /// <param name="request">The search criteria.</param>
    /// <param name="cancellationToken">A token to observe while waiting for the async operation to complete.</param>
    /// <returns>
    /// The articles, which may be an empty list, or one of these errors:
    /// <see cref="Hermes.Application.Errors.NewsKeywordRequiredError"/> or
    /// <see cref="Hermes.Application.Errors.UnsupportedNewsFilterError"/> if the news API cannot answer the search,
    /// <see cref="Hermes.Application.Errors.NewsPreviewLimitReachedError"/> if the daily limit is reached, or
    /// <see cref="Hermes.Application.Errors.NewsSearchUnavailableError"/> if the news API cannot be used.
    /// </returns>
    Task<Result<IReadOnlyList<NewsArticle>>> FetchPreviewArticlesAsync(
        UserId userId,
        NewsPreviewRequestDto request,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Fetches the articles for the preview of a newsletter: with its filters, like
    /// <see cref="FetchArticlesForSubscriptionAsync"/>, but with the limits and the cache of live searches.
    /// </summary>
    /// <param name="userId">The user who wants to see the preview.</param>
    /// <param name="subscription">The newsletter.</param>
    /// <param name="cancellationToken">A token to observe while waiting for the async operation to complete.</param>
    /// <returns>The articles, which may be an empty list, or the same errors as <see cref="FetchPreviewArticlesAsync(UserId, NewsPreviewRequestDto, CancellationToken)"/>.</returns>
    Task<Result<IReadOnlyList<NewsArticle>>> FetchNewsletterPreviewArticlesAsync(
        UserId userId,
        NewsletterSubscription subscription,
        CancellationToken cancellationToken = default);
}

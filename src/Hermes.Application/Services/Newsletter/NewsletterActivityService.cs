using FluentResults;
using Hermes.Application.DTOs.Email;
using Hermes.Application.DTOs.NewsArticle;
using Hermes.Application.DTOs.NewsletterSubscription;
using Hermes.Application.Errors;
using Hermes.Application.Options.Newsletter;
using Hermes.Application.Ports.Inbound;
using Hermes.Application.Ports.Outbound.Persistence;
using Hermes.Domain.Entities;
using Hermes.Domain.ValueObjects;
using Microsoft.Extensions.Options;
using Hermes.Application.DTOs.User;
using Hermes.Domain.Services;

namespace Hermes.Application.Services.Newsletter;

/// <summary>
/// Shows what a newsletter has sent (from the log of deliveries) and what it would send now (with the same choice of
/// articles as <see cref="NewsletterDigestService"/>).
/// </summary>
public sealed class NewsletterActivityService(
    INewsletterSubscriptionStore subscriptions,
    IUserStore users,
    INotificationLogRepository notificationLogs,
    IArticleFetchingService articleFetching,
    IOptions<NewsletterOptions> newsletterOptions,
    TimeProvider timeProvider) : INewsletterActivityService
{
    /// <inheritdoc />
    public async Task<Result<PagedNewsletterDeliveryListResponseDto>> GetDeliveriesAsync(
        UserId userId,
        NewsletterId newsId,
        int page,
        int pageSize,
        CancellationToken cancellationToken = default)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(page, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(pageSize, 1);

        if (await subscriptions.GetNewsByIdAsync(userId, newsId, cancellationToken) is null)
            return Result.Fail(new SubscriptionNotFoundError());

        // There are not that many deliveries, so pages beyond the largest number cannot have any.
        long skip = (long)(page - 1) * pageSize;
        if (skip > int.MaxValue - pageSize)
            return new PagedNewsletterDeliveryListResponseDto([], page, pageSize, HasNextPage: false);

        // One more than needed shows whether there is another page.
        IReadOnlyList<NotificationLog> logs = await notificationLogs.GetNewsletterDeliveriesAsync(
            userId, newsId, (int)skip, pageSize + 1, cancellationToken);

        return new PagedNewsletterDeliveryListResponseDto(
            [.. logs.Take(pageSize).Select(ToResponse)],
            page,
            pageSize,
            HasNextPage: logs.Count > pageSize);
    }

    /// <inheritdoc />
    public async Task<Result<NewsletterPreviewResponseDto>> GetPreviewAsync(
        UserId userId,
        NewsletterId newsId,
        CancellationToken cancellationToken = default)
    {
        NewsletterSubscription? subscription = await subscriptions.GetNewsByIdAsync(userId, newsId, cancellationToken);
        if (subscription is null)
            return Result.Fail(new SubscriptionNotFoundError());

        Result<IReadOnlyList<NewsArticle>> articles = await articleFetching.FetchNewsletterPreviewArticlesAsync(userId, subscription, cancellationToken);
        if (articles.IsFailed)
            return articles.ToResult();

        NewsletterSelection selection = NewsletterDigestService.SelectArticles(articles.Value);
        UserScopeDto? owner = await users.GetUserByIdAsync(userId, cancellationToken);
        TimeZoneInfo timeZone = UserTimeZone.Resolve(owner?.TimeZoneId, newsletterOptions.Value.GetTimeZone());
        DateTime localTime = TimeZoneInfo.ConvertTimeFromUtc(timeProvider.GetUtcNow().UtcDateTime, timeZone);
        return new NewsletterPreviewResponseDto(
            NewsletterDigestService.CreateSubject(newsId, localTime, selection.HasMadeUpArticles),
            selection.Articles);
    }

    /// <summary>
    /// The database returns times without a time zone. They are in UTC, and the answer must say so.
    /// </summary>
    private static NewsletterDeliveryResponseDto ToResponse(NotificationLog log) => new(
        ScheduledAtUtc: DateTime.SpecifyKind(log.ScheduledSlotUtc ?? log.CreatedAtUtc, DateTimeKind.Utc),
        SentAtUtc: log.SentAt is { } sentAt ? DateTime.SpecifyKind(sentAt, DateTimeKind.Utc) : null,
        Status: log.Status,
        FailedAttempts: log.RetryCount);
}

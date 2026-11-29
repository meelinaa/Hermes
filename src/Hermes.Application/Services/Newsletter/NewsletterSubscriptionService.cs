using FluentResults;
using Hermes.Application.DTOs.NewsletterSubscription;
using Hermes.Application.DTOs.User;
using Hermes.Application.Errors;
using Hermes.Application.Mapping;
using Hermes.Application.Options.Newsletter;
using Hermes.Application.Ports.Inbound;
using Hermes.Domain.Entities;
using Hermes.Domain.ValueObjects;
using Microsoft.Extensions.Options;
using Hermes.Application.Ports.Outbound.External;
using Hermes.Application.Ports.Outbound.Persistence;
using Hermes.Application.Ports.Outbound.Messaging;

namespace Hermes.Application.Services.Newsletter;

/// <summary>
/// Service implementation for managing newsletter subscription domain entities, schedule window assignments, and persistence operations.
/// Protects against abuse: active subscriptions require a verified email address, and the number of subscriptions per user is limited.
/// Every successful create/update/delete requests an immediate scheduler run so the next delivery slot reflects the change.
/// </summary>
public sealed class NewsletterSubscriptionService(
    INewsletterSubscriptionRepository db,
    IUserStore users,
    INewsletterSchedulerJobService schedulerJobs,
    INewsArticleProvider newsArticleProvider,
    IOptions<NewsletterOptions> newsletterOptions,
    TimeProvider timeProvider) : INewsletterSubscriptionService
{
    public async ValueTask<Result<NewsletterId>> SetNewsAsync(NewsletterSubscription news, CancellationToken cancellationToken = default)
    {
        if (news is null)
            return Result.Fail("News subscription cannot be null.");
        if (news.UserId.Value <= 0)
            return Result.Fail("Owning user ID must be greater than zero.");
            
        ScheduleWindow window = ScheduleWindow.EnsureForDigestScheduling(news.SendOnWeekdays, news.SendAtTimes);
        news.AssignDigestSchedule(window);

        Result activationCheck = await EnsureActivationAllowedAsync(news, cancellationToken).ConfigureAwait(false);
        if (activationCheck.IsFailed)
            return activationCheck;

        bool stored = await db
            .TrySetNewsAsync(news, NewsletterSubscription.MAX_SUBSCRIPTIONS_PER_USER, cancellationToken)
            .ConfigureAwait(false);
        if (!stored)
            return Result.Fail(new SubscriptionLimitReachedError(NewsletterSubscription.MAX_SUBSCRIPTIONS_PER_USER));

        await AdvanceDigestSlotAfterMutationAsync(news, cancellationToken).ConfigureAwait(false);
        schedulerJobs.RequestRunAfterNewsMutation();
        return Result.Ok(news.Id);
    }

    public async ValueTask<Result> UpdateNewsAsync(NewsletterSubscription news, CancellationToken cancellationToken = default)
    {
        if (news is null)
            return Result.Fail("News subscription cannot be null.");
            
        ScheduleWindow window = ScheduleWindow.EnsureForDigestScheduling(news.SendOnWeekdays, news.SendAtTimes);
        news.AssignDigestSchedule(window);

        Result activationCheck = await EnsureActivationAllowedAsync(news, cancellationToken).ConfigureAwait(false);
        if (activationCheck.IsFailed)
            return activationCheck;

        await db.UpdateNewsAsync(news, cancellationToken).ConfigureAwait(false);
        await AdvanceDigestSlotAfterMutationAsync(news, cancellationToken).ConfigureAwait(false);
        schedulerJobs.RequestRunAfterNewsMutation();
        return Result.Ok();
    }

    /// <summary>
    /// Checks that the owner may have this subscription in its current state: an active one requires a verified email address.
    /// Paused subscriptions can always be saved, so users can prepare one before verifying, and pausing never fails.
    /// </summary>
    /// <param name="news">The subscription about to be saved.</param>
    /// <param name="cancellationToken">A token to observe while waiting for the async operation to complete.</param>
    /// <returns>Success, or a <see cref="UserNotFoundError"/> or <see cref="EmailNotVerifiedError"/>.</returns>
    private async ValueTask<Result> EnsureActivationAllowedAsync(NewsletterSubscription news, CancellationToken cancellationToken)
    {
        if (!news.IsEnabled)
            return Result.Ok();

        UserScopeDto? owner = await users.GetUserByIdAsync(news.UserId, cancellationToken).ConfigureAwait(false);
        if (owner is null)
            return Result.Fail(new UserNotFoundError(news.UserId.Value));

        if (!owner.IsEmailVerified)
            return Result.Fail(new EmailNotVerifiedError());

        NewsQuerySupport support = newsArticleProvider.GetSupport(NewsArticleQueryMapper.FromSubscription(news));
        return support.ToError() is { } error ? Result.Fail(error) : Result.Ok();
    }

    private async ValueTask AdvanceDigestSlotAfterMutationAsync(NewsletterSubscription news, CancellationToken cancellationToken)
    {
        TimeZoneInfo zone = NewsletterSchedulingProvider.ResolveTimeZone(newsletterOptions.Value.TimeZoneId);
        await db.AdvanceNextDigestSlotAsync(news.Id, news.UserId, zone, timeProvider.GetUtcNow().UtcDateTime, cancellationToken)
            .ConfigureAwait(false);
    }

    public async ValueTask<Result> DeleteNewsAsync(NewsletterSubscription news, CancellationToken cancellationToken = default)
    {
        if (news is null)
            return Result.Fail("News subscription cannot be null.");
            
        await db.DeleteNewsAsync(news, cancellationToken).ConfigureAwait(false);
        schedulerJobs.RequestRunAfterNewsMutation();
        return Result.Ok();
    }

    public async ValueTask<Result<NewsletterSubscription>> GetNewsByIdAsync(UserId userId, NewsletterId id, CancellationToken cancellationToken = default)
    {
        if (userId.Value <= 0)
            return Result.Fail("User id must be greater than zero.");
        if (id.Value <= 0)
            return Result.Fail("News id must be greater than zero.");
            
        NewsletterSubscription? news = await db.GetNewsByIdAsync(userId, id, cancellationToken).ConfigureAwait(false);
        if (news is null)
            return Result.Fail($"Newsletter subscription with id '{id.Value}' not found for user '{userId.Value}'.");
            
        return Result.Ok(news);
    }

    public async ValueTask<Result<NewsletterSubscription>> FindNewsByIdAsync(NewsletterId id, CancellationToken cancellationToken = default)
    {
        if (id.Value <= 0)
            return Result.Fail("News id must be greater than zero.");
            
        NewsletterSubscription? news = await db.FindNewsByIdAsync(id, cancellationToken).ConfigureAwait(false);
        if (news is null)
            return Result.Fail($"Newsletter subscription with id '{id.Value}' not found.");
            
        return Result.Ok(news);
    }

    public async ValueTask<Result<NewsletterSubscriptionListResultDto>> GetNewsListAsync(NewsletterSubscriptionListQueryDto query, CancellationToken cancellationToken = default)
    {
        if (query is null)
            return Result.Fail("Query cannot be null.");
        if (query.UserId <= 0)
            return Result.Fail("User id must be greater than zero.");
        if (query.Page < 1)
            return Result.Fail("Page must be at least 1.");
        if (query.PageSize < 1)
            return Result.Fail("Page size must be at least 1.");
        if (query.AfterId is not null && query.SortDescending)
            return Result.Fail("Cursor pagination (afterId) is only supported with ascending id order (sort=id or omit sort).");

        NewsletterSubscriptionListResultDto result = await db.GetNewsListAsync(query, cancellationToken).ConfigureAwait(false);
        return Result.Ok(result);
    }

    public async ValueTask<Result<int>> DeleteAllNewsByUserAsync(UserId userId, CancellationToken cancellationToken = default)
    {
        if (userId.Value <= 0)
            return Result.Fail("User id must be greater than zero.");
            
        int count = await db.DeleteAllNewsByUserAsync(userId, cancellationToken).ConfigureAwait(false);
        return Result.Ok(count);
    }
}

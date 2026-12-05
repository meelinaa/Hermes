namespace Hermes.Application.Services.Newsletter;

/// <summary>
/// Service implementation for managing newsletter subscription domain entities, schedule window assignments, and persistence operations.
/// Protects against abuse: active subscriptions require a verified email address, and the number of subscriptions per user is limited.
/// </summary>
public sealed class NewsletterSubscriptionService(
    INewsletterSubscriptionStore db,
    IUserStore users,
    INewsArticleProvider newsArticleProvider,
    IOptions<NewsletterOptions> newsletterOptions,
    TimeProvider timeProvider) : INewsletterSubscriptionService
{
    public async Task<Result<NewsletterId>> SetNewsAsync(NewsletterSubscription news, CancellationToken cancellationToken = default)
    {
        if (news is null)
            return Result.Fail("News subscription cannot be null.");
        if (news.UserId.Value <= 0)
            return Result.Fail("Owning user ID must be greater than zero.");

        Result check = await PrepareAsync(news, cancellationToken);
        if (check.IsFailed)
            return check;

        bool stored = await db
            .TrySetNewsAsync(news, NewsletterSubscription.MAX_SUBSCRIPTIONS_PER_USER, cancellationToken);
        if (!stored)
            return Result.Fail(new SubscriptionLimitReachedError(NewsletterSubscription.MAX_SUBSCRIPTIONS_PER_USER));

        return Result.Ok(news.Id);
    }

    public async Task<Result> UpdateNewsAsync(
        UserId userId,
        NewsletterId id,
        UpdateNewsletterSubscriptionRequestDto request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        await using INewsletterSubscriptionChange? change = await db.BeginChangeAsync(userId, id, cancellationToken);
        if (change is null)
            return Result.Fail(new SubscriptionNotFoundError());

        NewsletterSubscription news = change.Newsletter;
        news.UpdateFilters(request.Keywords, request.Category, request.Languages, request.Countries);
        news.AssignDigestSchedule(ScheduleWindow.EnsureForDigestScheduling(request.SendOnWeekdays, request.SendAtTimes));
        if (request.IsEnabled is { } isEnabled)
            SetEnabled(news, isEnabled);

        return await SaveIfAllowedAsync(change, cancellationToken);
    }

    public async Task<Result> SetNewsEnabledAsync(UserId userId, NewsletterId id, bool isEnabled, CancellationToken cancellationToken = default)
    {
        await using INewsletterSubscriptionChange? change = await db.BeginChangeAsync(userId, id, cancellationToken);
        if (change is null)
            return Result.Fail(new SubscriptionNotFoundError());

        SetEnabled(change.Newsletter, isEnabled);
        return await SaveIfAllowedAsync(change, cancellationToken);
    }

    private static void SetEnabled(NewsletterSubscription news, bool isEnabled)
    {
        if (isEnabled)
            news.Enable();
        else
            news.Disable();
    }

    /// <summary>
    /// Saves a changed subscription if <see cref="PrepareAsync"/> allows it. Otherwise, the change is discarded.
    /// </summary>
    private async Task<Result> SaveIfAllowedAsync(INewsletterSubscriptionChange change, CancellationToken cancellationToken)
    {
        Result check = await PrepareAsync(change.Newsletter, cancellationToken);
        if (check.IsSuccess)
            await change.SaveAsync(cancellationToken);

        return check;
    }

    /// <summary>
    /// Checks a subscription before it is saved. Also plans its next newsletter if there is none yet, e.g. after the schedule
    /// has changed. An overdue one stays planned, so the worker still sends it.
    /// </summary>
    private async Task<Result> PrepareAsync(NewsletterSubscription news, CancellationToken cancellationToken)
    {
        news.AssignDigestSchedule(ScheduleWindow.EnsureForDigestScheduling(news.SendOnWeekdays, news.SendAtTimes));

        UserScopeDto? owner = await users.GetUserByIdAsync(news.UserId, cancellationToken);
        Result activationCheck = EnsureActivationAllowed(news, owner);
        if (activationCheck.IsSuccess && news.NextDigestSlotUtc is null)
        {
            // In the time zone of the owner, because the send times mean their local time.
            news.SetNextDigestSlot(NewsletterNextRunCalculator.ComputeNextOccurrenceUtcAfter(
                news.SendOnWeekdays,
                news.SendAtTimes,
                UserTimeZone.Resolve(owner?.TimeZoneId, newsletterOptions.Value.GetTimeZone()),
                timeProvider.GetUtcNow().UtcDateTime));
        }

        return activationCheck;
    }

    /// <summary>
    /// Checks that the owner may have this subscription in its current state: an active one requires a verified email address.
    /// Paused subscriptions can always be saved, so users can prepare one before verifying, and pausing never fails.
    /// </summary>
    /// <param name="news">The subscription about to be saved.</param>
    /// <param name="owner">The owner, or <see langword="null"/> if the account does not exist.</param>
    /// <returns>Success, or a <see cref="UserNotFoundError"/> or <see cref="EmailNotVerifiedError"/>.</returns>
    private Result EnsureActivationAllowed(NewsletterSubscription news, UserScopeDto? owner)
    {
        if (!news.IsEnabled)
            return Result.Ok();

        if (owner is null)
            return Result.Fail(new UserNotFoundError(news.UserId.Value));

        if (!owner.IsEmailVerified)
            return Result.Fail(new EmailNotVerifiedError());

        NewsQuerySupport support = newsArticleProvider.GetSupport(NewsArticleQueryMapper.FromSubscription(news));
        return support.ToError() is { } error ? Result.Fail(error) : Result.Ok();
    }

    public async Task<Result> DeleteNewsAsync(UserId userId, NewsletterId id, CancellationToken cancellationToken = default)
    {
        bool deleted = await db.TryDeleteNewsAsync(userId, id, cancellationToken);
        return deleted ? Result.Ok() : Result.Fail(new SubscriptionNotFoundError());
    }

    public async Task<Result<NewsletterSubscription>> GetNewsByIdAsync(UserId userId, NewsletterId id, CancellationToken cancellationToken = default)
    {
        if (userId.Value <= 0)
            return Result.Fail("User id must be greater than zero.");
        if (id.Value <= 0)
            return Result.Fail("News id must be greater than zero.");

        NewsletterSubscription? news = await db.GetNewsByIdAsync(userId, id, cancellationToken);
        if (news is null)
            return Result.Fail($"Newsletter subscription with id '{id.Value}' not found for user '{userId.Value}'.");

        return Result.Ok(news);
    }

    public async Task<Result<NewsletterSubscriptionListResultDto>> GetNewsListAsync(NewsletterSubscriptionListQueryDto query, CancellationToken cancellationToken = default)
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

        NewsletterSubscriptionListResultDto result = await db.GetNewsListAsync(query, cancellationToken);
        return Result.Ok(result);
    }

    public async Task<Result<int>> DeleteAllNewsByUserAsync(UserId userId, CancellationToken cancellationToken = default)
    {
        if (userId.Value <= 0)
            return Result.Fail("User id must be greater than zero.");

        int count = await db.DeleteAllNewsByUserAsync(userId, cancellationToken);
        return Result.Ok(count);
    }
}

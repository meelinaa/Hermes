namespace Hermes.Infrastructure.Adapters.Outbound.Persistence.Repositories;

/// <summary>
/// Stores the newsletters of the users. Planning them has its own class (NewsletterScheduleRepository).
/// </summary>
internal sealed class NewsletterSubscriptionRepository(HermesDbContext db) : INewsletterSubscriptionStore
{
    /// <inheritdoc />
    public async ValueTask<bool> TrySetNewsAsync(
        NewsletterSubscription news,
        int maxSubscriptionsPerUser,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(news);
        ArgumentOutOfRangeException.ThrowIfLessThan(maxSubscriptionsPerUser, 1);
        if (news.Id.Value != 0)
            throw new ArgumentException("Insert requires news id 0; use update for an existing row.", nameof(news));

        // READ COMMITTED: after waiting for the lock, the count must include rows that were committed in the meantime.
        await using IDbContextTransaction transaction = await db.Database
            .BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken);

        // Locks the owner's row until the transaction ends, so inserts for the same user run one after another.
        List<int> lockedOwnerIds = await db.Database
            .SqlQueryRaw<int>(SqlStatements.SelectUserIdForUpdate, new MySqlParameter("userId", news.UserId.Value))
            .ToListAsync(cancellationToken);
        if (lockedOwnerIds.Count == 0)
            throw new UserNotFoundException($"No user with id {news.UserId.Value} exists.");

        int existingCount = await db.NewsletterSubscriptions
            .CountAsync(newsEntity => newsEntity.UserId == news.UserId, cancellationToken);
        if (existingCount >= maxSubscriptionsPerUser)
            return false;

        await db.NewsletterSubscriptions.AddAsync(news, cancellationToken);
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return true;
    }

    /// <inheritdoc />
    public async ValueTask<bool> TryChangeNewsAsync(
        UserId userId,
        NewsletterId id,
        Func<NewsletterSubscription, ValueTask<bool>> change,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(change);

        // READ COMMITTED: otherwise, searching for an ID that does not exist would also block new subscriptions.
        await using IDbContextTransaction transaction = await db.Database
            .BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken);

        // Waits for other changes, reads the result, and locks the row until the transaction ends. Do not add LINQ methods that
        // change this SQL, because EF would then wrap it in another query.
        List<NewsletterSubscription> rows = await db.NewsletterSubscriptions
            .FromSqlRaw(
                SqlStatements.SelectNewsletterForUpdate,
                new MySqlParameter("newsletterId", id.Value),
                new MySqlParameter("userId", userId.Value))
            .AsNoTracking()
            .ToListAsync(cancellationToken);
        if (rows.Count == 0)
            return false;

        if (await change(rows[0]))
        {
            db.NewsletterSubscriptions.Update(rows[0]);
            await db.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
        }

        return true;
    }

    /// <inheritdoc />
    public async ValueTask<bool> TryDisableNewsAsync(UserId userId, NewsletterId id, CancellationToken cancellationToken = default)
    {
        int updated = await db.NewsletterSubscriptions
            .Where(newsEntity => newsEntity.Id == id && newsEntity.UserId == userId && newsEntity.IsEnabled)
            .ExecuteUpdateAsync(setters => setters.SetProperty(newsEntity => newsEntity.IsEnabled, false), cancellationToken);
        return updated == 1;
    }

    /// <inheritdoc />
    public async ValueTask<bool> TryDeleteNewsAsync(UserId userId, NewsletterId id, CancellationToken cancellationToken = default)
    {
        int deleted = await db.NewsletterSubscriptions
            .Where(newsEntity => newsEntity.Id == id && newsEntity.UserId == userId)
            .ExecuteDeleteAsync(cancellationToken);
        return deleted == 1;
    }

    /// <summary>
    /// Retrieves a paged list of newsletter subscriptions matching the query parameters.
    /// </summary>
    public async ValueTask<NewsletterSubscriptionListResultDto> GetNewsListAsync(NewsletterSubscriptionListQueryDto query, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(query);
        if (query.UserId <= 0)
            throw new ArgumentOutOfRangeException(nameof(query), query.UserId, "User id must be greater than zero.");
        if (query.Page < 1)
            throw new ArgumentOutOfRangeException(nameof(query), query.Page, "Page must be at least 1.");
        if (query.PageSize < 1)
            throw new ArgumentOutOfRangeException(nameof(query), query.PageSize, "Page size must be at least 1.");

        FluentResults.Result existsResult = await UserExistenceValidator.EnsureExistsAsync(db, new UserId(query.UserId), cancellationToken);
        if (existsResult.IsFailed)
            throw new UserNotFoundException(existsResult.Errors[0].Message);

        IQueryable<NewsletterSubscription> filtered = FilterNews(query).AsNoTracking();

        if (query.AfterId is int after)
        {
            NewsletterId afterId = new(after);
            IQueryable<NewsletterSubscription> cursorQuery = filtered.OrderBy(n => n.Id).Where(n => n.Id > afterId);
            List<NewsletterSubscription> window = await cursorQuery
                .Take(query.PageSize + 1)
                .ToListAsync(cancellationToken);
            bool hasNext = window.Count > query.PageSize;
            if (hasNext)
                window.RemoveAt(window.Count - 1);
            int? nextAfter = hasNext && window.Count > 0 ? window[^1].Id.Value : null;
            return new NewsletterSubscriptionListResultDto(window, 1, query.PageSize, null, null, hasNext, nextAfter);
        }

        IQueryable<NewsletterSubscription> ordered = query.SortDescending
            ? filtered.OrderByDescending(n => n.Id)
            : filtered.OrderBy(n => n.Id);

        int total = await ordered.CountAsync(cancellationToken);

        // Calculated as long, because a very high page number would exceed the int range and result in a negative offset.
        long skip = (long)(query.Page - 1) * query.PageSize;
        List<NewsletterSubscription> items = skip >= total
            ? []
            : await ordered
                .Skip((int)skip)
                .Take(query.PageSize)
                .ToListAsync(cancellationToken);
        int totalPages = query.PageSize > 0 ? (int)Math.Ceiling(total / (double)query.PageSize) : 0;
        bool hasNextPage = skip + items.Count < total;
        return new NewsletterSubscriptionListResultDto(items, query.Page, query.PageSize, total, totalPages, hasNextPage, null);
    }

    /// <summary>
    /// Selects the user's subscriptions that match the search and the category. Uses SQL because LINQ cannot filter JSON columns.
    /// A filter that is <see langword="null"/> is skipped.
    /// </summary>
    private IQueryable<NewsletterSubscription> FilterNews(NewsletterSubscriptionListQueryDto query)
    {
        // Same format as in the column, e.g. "Technology" including the quotes.
        string? category = query.Category is { } value ? JsonSerializer.Serialize(value, HermesJsonOptions._forEnums) : null;
        string? keywordPattern = CreateContainsPattern(query.Search);

        return db.NewsletterSubscriptions.FromSqlRaw(
            SqlStatements.SelectFilteredNewslettersOfUser,
            new MySqlParameter("userId", query.UserId),
            new MySqlParameter("category", (object?)category ?? DBNull.Value),
            new MySqlParameter("keywordPattern", (object?)keywordPattern ?? DBNull.Value));
    }

    /// <summary>
    /// Creates a search pattern that finds the text anywhere. "!" escapes the wildcards, so they are treated as normal characters.
    /// </summary>
    /// <returns>The pattern, or <see langword="null"/> if there is nothing to search for.</returns>
    private static string? CreateContainsPattern(string? search) =>
        string.IsNullOrWhiteSpace(search) ? null : $"%{Regex.Replace(search.Trim(), "[!%_]", "!$0")}%";

    /// <inheritdoc />
    public async ValueTask<NewsletterSubscription?> GetNewsByIdAsync(UserId userId, NewsletterId id, CancellationToken cancellationToken = default)
    {
        if (userId.Value <= 0)
            throw new ArgumentOutOfRangeException(nameof(userId), userId.Value, "User id must be greater than zero.");
        if (id.Value <= 0)
            throw new ArgumentOutOfRangeException(nameof(id), id.Value, "News id must be greater than zero.");

        return await db.NewsletterSubscriptions.AsNoTracking()
            .FirstOrDefaultAsync(newsEntity => newsEntity.Id == id && newsEntity.UserId == userId, cancellationToken);
    }

    /// <summary>
    /// Deletes all newsletter subscriptions belonging to a user.
    /// </summary>
    public async ValueTask<int> DeleteAllNewsByUserAsync(UserId userId, CancellationToken cancellationToken = default)
    {
        if (userId.Value <= 0)
            throw new ArgumentOutOfRangeException(nameof(userId), "User id must be greater than zero.");
        return await db.NewsletterSubscriptions.Where(newsEntity => newsEntity.UserId == userId)
            .ExecuteDeleteAsync(cancellationToken);
    }
}

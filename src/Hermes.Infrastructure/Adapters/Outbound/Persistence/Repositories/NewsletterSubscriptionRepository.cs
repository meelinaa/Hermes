using System.Data;
using System.Text.Json;
using Hermes.Application.DTOs.NewsletterSubscription;
using Hermes.Domain.Entities;
using Hermes.Domain.Enums;
using Hermes.Domain.Exceptions;
using Hermes.Infrastructure.Adapters.Outbound.Persistence.Data;
using Hermes.Infrastructure.Adapters.Outbound.Persistence.Validators;
using Hermes.Domain.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Hermes.Domain.ValueObjects;
using Hermes.Application.Ports.Outbound.Persistence;

namespace Hermes.Infrastructure.Adapters.Outbound.Persistence.Repositories;

/// <summary>
/// Infrastructure store implementing data persistence for newsletter subscriptions.
/// </summary>
public sealed class NewsletterSubscriptionRepository(HermesDbContext db) : INewsletterSubscriptionRepository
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
            .BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken)
            .ConfigureAwait(false);

        // Locks the owner's row until the transaction ends, so inserts for the same user run one after another.
        List<int> lockedOwnerIds = await db.Database
            .SqlQuery<int>($"SELECT Id FROM users WHERE Id = {news.UserId.Value} FOR UPDATE")
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        if (lockedOwnerIds.Count == 0)
            throw new UserNotFoundException($"No user with id {news.UserId.Value} exists.");

        int existingCount = await db.NewsletterSubscriptions
            .CountAsync(newsEntity => newsEntity.UserId == news.UserId, cancellationToken)
            .ConfigureAwait(false);
        if (existingCount >= maxSubscriptionsPerUser)
            return false;

        await db.NewsletterSubscriptions.AddAsync(news, cancellationToken).ConfigureAwait(false);
        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        return true;
    }

    /// <summary>
    /// Updates an existing newsletter subscription in the database.
    /// </summary>
    public async ValueTask UpdateNewsAsync(NewsletterSubscription news, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(news);
        if (news.UserId.Value <= 0)
            throw new ArgumentException("News.UserId must be greater than zero.", nameof(news));
        if (news.Id.Value <= 0)
            throw new NewsletterSubscriptionNotFoundException("A valid news id is required for update.");

        NewsletterSubscription? existing = await db.NewsletterSubscriptions.AsNoTracking()
            .FirstOrDefaultAsync(newsEntity => newsEntity.Id == news.Id, cancellationToken)
            .ConfigureAwait(false);
        if (existing is null)
            throw new NewsletterSubscriptionNotFoundException($"News with id {news.Id} was not found.");
        if (existing.UserId != news.UserId)
            throw new NewsletterSubscriptionAccessDeniedException("This news entry belongs to another user.");

        var existsResult = await UserExistenceValidator.EnsureExistsAsync(db, news.UserId, cancellationToken).ConfigureAwait(false);
        if (existsResult.IsFailed)
            throw new UserNotFoundException(existsResult.Errors[0].Message);
        db.NewsletterSubscriptions.Update(news);
        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async ValueTask<bool> TryDisableNewsAsync(UserId userId, NewsletterId id, CancellationToken cancellationToken = default)
    {
        int updated = await db.NewsletterSubscriptions
            .Where(newsEntity => newsEntity.Id == id && newsEntity.UserId == userId && newsEntity.IsEnabled)
            .ExecuteUpdateAsync(setters => setters.SetProperty(newsEntity => newsEntity.IsEnabled, false), cancellationToken)
            .ConfigureAwait(false);
        return updated == 1;
    }

    /// <summary>
    /// Deletes a specific newsletter subscription from the database.
    /// </summary>
    public async ValueTask DeleteNewsAsync(NewsletterSubscription news, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(news);
        if (news.Id.Value <= 0)
            throw new ArgumentException("News id must be greater than zero.", nameof(news));
        if (news.UserId.Value <= 0)
            throw new ArgumentException("News.UserId must be greater than zero.", nameof(news));

        bool exists = await db.NewsletterSubscriptions.AsNoTracking()
            .AnyAsync(newsEntity => newsEntity.Id == news.Id && newsEntity.UserId == news.UserId, cancellationToken)
            .ConfigureAwait(false);
        if (!exists)
            throw new NewsletterSubscriptionNotFoundException($"News with id {news.Id} was not found for user {news.UserId}.");

        db.NewsletterSubscriptions.Remove(news);
        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Retrieves a paged list of newsletter subscriptions matching the query parameters.
    /// </summary>
    public async ValueTask<NewsletterSubscriptionListResultDto> GetNewsListAsync(NewsletterSubscriptionListQueryDto query, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(query);
        if (query.UserId <= 0)
            throw new ArgumentOutOfRangeException(nameof(query.UserId), query.UserId, "User id must be greater than zero.");
        if (query.Page < 1)
            throw new ArgumentOutOfRangeException(nameof(query.Page), query.Page, "Page must be at least 1.");
        if (query.PageSize < 1)
            throw new ArgumentOutOfRangeException(nameof(query.PageSize), query.PageSize, "Page size must be at least 1.");

        var existsResult = await UserExistenceValidator.EnsureExistsAsync(db, new UserId(query.UserId), cancellationToken).ConfigureAwait(false);
        if (existsResult.IsFailed)
            throw new UserNotFoundException(existsResult.Errors[0].Message);

        IQueryable<NewsletterSubscription> filtered = db.NewsletterSubscriptions.AsNoTracking().Where(n => n.UserId == new UserId(query.UserId));

        if (query.Category is NewsCategory category)
            filtered = filtered.Where(n => n.Category != null && n.Category.Contains(category));

        if (!string.IsNullOrWhiteSpace(query.Search))
        {
            string term = query.Search.Trim();
            if (term.Length > 200)
                term = term[..200];

            filtered = filtered.Where(n => n.Keywords != null && n.Keywords.Any(k => k.Contains(term)));
        }

        if (query.AfterId is int after)
        {
            NewsletterId afterId = new(after);
            IQueryable<NewsletterSubscription> cursorQuery = filtered.OrderBy(n => n.Id).Where(n => n.Id > afterId);
            List<NewsletterSubscription> window = await cursorQuery
                .Take(query.PageSize + 1)
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false);
            bool hasNext = window.Count > query.PageSize;
            if (hasNext)
                window.RemoveAt(window.Count - 1);
            int? nextAfter = hasNext && window.Count > 0 ? window[^1].Id.Value : null;
            return new NewsletterSubscriptionListResultDto(window, 1, query.PageSize, null, null, hasNext, nextAfter);
        }

        IQueryable<NewsletterSubscription> ordered = query.SortDescending
            ? filtered.OrderByDescending(n => n.Id)
            : filtered.OrderBy(n => n.Id);

        int total = await ordered.CountAsync(cancellationToken).ConfigureAwait(false);
        int skip = (query.Page - 1) * query.PageSize;
        List<NewsletterSubscription> items = await ordered
            .Skip(skip)
            .Take(query.PageSize)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        int totalPages = query.PageSize > 0 ? (int)Math.Ceiling(total / (double)query.PageSize) : 0;
        bool hasNextPage = skip + items.Count < total;
        return new NewsletterSubscriptionListResultDto(items, query.Page, query.PageSize, total, totalPages, hasNextPage, null);
    }

    /// <summary>
    /// Retrieves enabled subscriptions due up to the end of the specified slot, including overdue ones (see port docs).
    /// Uses database SQL queries for complex JSON searches (MySQL specific).
    /// </summary>
    public async ValueTask<List<(NewsletterId NewsId, UserId UserId, DateTime SlotUtc)>> GetDueNewsScheduleForSlotAsync(
        Weekdays weekday,
        int hour,
        int minute,
        DateTime slotStartUtc,
        DateTime slotEndUtc,
        CancellationToken cancellationToken = default)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(hour, 0);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(hour, 23);
        ArgumentOutOfRangeException.ThrowIfLessThan(minute, 0);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(minute, 59);

        DateTime slotStart = DateTime.SpecifyKind(slotStartUtc, DateTimeKind.Utc);
        DateTime slotEnd = DateTime.SpecifyKind(slotEndUtc, DateTimeKind.Utc);

        // No lower bound: overdue slots (missed minutes) must stay selectable, otherwise the subscription never fires again.
        var materialized = await db.NewsletterSubscriptions.AsNoTracking()
            .Where(n => n.IsEnabled
                && n.NextDigestSlotUtc != null
                && n.NextDigestSlotUtc < slotEnd
                && db.Users.Any(u => u.Id == n.UserId && u.IsEmailVerified))
            .OrderBy(n => n.Id)
            .Select(n => new { n.Id, n.UserId, Slot = n.NextDigestSlotUtc!.Value })
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        string weekdayLabel = JsonSerializer.Deserialize<string>(JsonSerializer.Serialize(weekday, HermesJsonOptions._forEnums))!;
        string timeLabel = JsonSerializer.Deserialize<string>(JsonSerializer.Serialize(new TimeOnly(hour, minute)))!;
        List<DueNewsScheduleSlotRow> fromJson = await db.Database
            .SqlQueryRaw<DueNewsScheduleSlotRow>(
                """
                SELECT n.Id AS Id, n.UserId AS UserId
                FROM news n
                INNER JOIN users u ON u.Id = n.UserId AND u.IsEmailVerified = 1
                WHERE n.Id > 0 AND n.UserId > 0
                  AND n.IsEnabled = 1
                  AND n.NextDigestSlotUtc IS NULL
                  AND JSON_SEARCH(
                    IF(
                      n.SendOnWeekdays IS NOT NULL
                      AND CHAR_LENGTH(TRIM(n.SendOnWeekdays)) > 0
                      AND JSON_VALID(n.SendOnWeekdays),
                      n.SendOnWeekdays,
                      '[]'),
                      'one',
                      {0},
                      NULL,
                      '$[*]') IS NOT NULL
                  AND JSON_SEARCH(
                    IF(
                      n.SendAtTimes IS NOT NULL
                      AND CHAR_LENGTH(TRIM(n.SendAtTimes)) > 0
                      AND JSON_VALID(n.SendAtTimes),
                      n.SendAtTimes,
                      '[]'),
                      'one',
                      {1},
                      NULL,
                      '$[*]') IS NOT NULL
                ORDER BY n.Id
                """,
                weekdayLabel,
                timeLabel)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        // Both sources are disjoint (NextDigestSlotUtc set vs. NULL); the dictionary only guards against duplicates.
        Dictionary<int, (NewsletterId NewsId, UserId UserId, DateTime SlotUtc)> merged = new();
        foreach (var item in materialized)
            merged.TryAdd(item.Id.Value, (item.Id, item.UserId, DateTime.SpecifyKind(item.Slot, DateTimeKind.Utc)));
        foreach (DueNewsScheduleSlotRow row in fromJson)
            merged.TryAdd(row.Id, (new NewsletterId(row.Id), new UserId(row.UserId), slotStart));

        return merged.OrderBy(kv => kv.Key).Select(kv => kv.Value).ToList();
    }

    /// <summary>
    /// Atomically calculates and advances the next digest run slot for a newsletter subscription if not already advanced past the reference time.
    /// </summary>
    public async ValueTask AdvanceNextDigestSlotAsync(
        NewsletterId newsId,
        UserId userId,
        TimeZoneInfo newsletterTimeZone,
        DateTime referenceUtcExclusive,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(newsletterTimeZone);

        var schedule = await db.NewsletterSubscriptions.AsNoTracking()
            .Where(n => n.Id == newsId && n.UserId == userId)
            .Select(n => new { n.SendOnWeekdays, n.SendAtTimes, n.NextDigestSlotUtc })
            .FirstOrDefaultAsync(cancellationToken)
            .ConfigureAwait(false);

        if (schedule is null || schedule.SendOnWeekdays.Count == 0 || schedule.SendAtTimes.Count == 0)
            return;

        if (schedule.NextDigestSlotUtc != null && schedule.NextDigestSlotUtc > referenceUtcExclusive)
            return; // Already advanced past this slot

        DateTime? next = NewsletterNextRunCalculator.ComputeNextOccurrenceUtcAfter(
            schedule.SendOnWeekdays,
            schedule.SendAtTimes,
            newsletterTimeZone,
            referenceUtcExclusive);

        if (!next.HasValue)
            return;

        if (db.Database.ProviderName == "Microsoft.EntityFrameworkCore.InMemory")
        {
            NewsletterSubscription? row = await db.NewsletterSubscriptions
                .FirstOrDefaultAsync(n => n.Id == newsId && n.UserId == userId && (n.NextDigestSlotUtc == null || n.NextDigestSlotUtc <= referenceUtcExclusive), cancellationToken)
                .ConfigureAwait(false);

            if (row is not null)
            {
                row.SetNextDigestSlot(next.Value);
                await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
            }

            return;
        }

        await db.NewsletterSubscriptions
            .Where(n => n.Id == newsId && n.UserId == userId && (n.NextDigestSlotUtc == null || n.NextDigestSlotUtc <= referenceUtcExclusive))
            .ExecuteUpdateAsync(setters => setters.SetProperty(n => n.NextDigestSlotUtc, next.Value), cancellationToken)
            .ConfigureAwait(false);
    }

    /// <summary>
    /// Retrieves a newsletter subscription by ID for a specific user. Throws exception if not found.
    /// </summary>
    public async ValueTask<NewsletterSubscription?> GetNewsByIdAsync(UserId userId, NewsletterId id, CancellationToken cancellationToken = default)
    {
        if (userId.Value <= 0)
            throw new ArgumentOutOfRangeException(nameof(userId), userId.Value, "User id must be greater than zero.");
        if (id.Value <= 0)
            throw new ArgumentOutOfRangeException(nameof(id), id.Value, "News id must be greater than zero.");

        NewsletterSubscription? news = await db.NewsletterSubscriptions.AsNoTracking()
            .FirstOrDefaultAsync(newsEntity => newsEntity.Id == id && newsEntity.UserId == userId, cancellationToken)
            .ConfigureAwait(false);
        return news is null ? throw new NewsletterSubscriptionNotFoundException() : news;
    }

    /// <summary>
    /// Finds a newsletter subscription by its ID. Returns null if not found.
    /// </summary>
    public async ValueTask<NewsletterSubscription?> FindNewsByIdAsync(NewsletterId id, CancellationToken cancellationToken = default)
    {
        if (id.Value <= 0)
            throw new ArgumentOutOfRangeException(nameof(id), id.Value, "News id must be greater than zero.");

        return await db.NewsletterSubscriptions.AsNoTracking()
            .FirstOrDefaultAsync(newsEntity => newsEntity.Id == id, cancellationToken)
            .ConfigureAwait(false);
    }

    /// <summary>
    /// Deletes all newsletter subscriptions belonging to a user.
    /// </summary>
    public async ValueTask<int> DeleteAllNewsByUserAsync(UserId userId, CancellationToken cancellationToken = default)
    {
        if (userId.Value <= 0)
            throw new ArgumentOutOfRangeException(nameof(userId), "User id must be greater than zero.");
        return await db.NewsletterSubscriptions.Where(newsEntity => newsEntity.UserId == userId)
            .ExecuteDeleteAsync(cancellationToken)
            .ConfigureAwait(false);
    }

    private sealed class DueNewsScheduleSlotRow
    {
        public int Id { get; set; }
        public int UserId { get; set; }
    }
}

using System.Text.Json;
using Hermes.Domain.Entities;
using Hermes.Domain.Enums;
using Hermes.Domain.Exceptions;
using Hermes.Infrastructure.Adapters.Outbound.Persistence.Data;
using Hermes.Domain.Services;
using Microsoft.EntityFrameworkCore;
using Hermes.Domain.ValueObjects;
using Hermes.Application.Ports.Outbound.Persistence;

namespace Hermes.Infrastructure.Adapters.Outbound.Persistence.Repositories;

/// <summary>
/// Finds the newsletters that are due and plans the next one in the time zone of the owner.
/// </summary>
internal sealed class NewsletterScheduleRepository(HermesDbContext db) : INewsletterSchedulerStore
{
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
            .ToListAsync(cancellationToken);

        string weekdayLabel = JsonSerializer.Deserialize<string>(JsonSerializer.Serialize(weekday, HermesJsonOptions._forEnums))!;
        string timeLabel = JsonSerializer.Deserialize<string>(JsonSerializer.Serialize(new TimeOnly(hour, minute)))!;
        List<DueNewsScheduleSlotRow> fromJson = await db.Database
            .SqlQueryRaw<DueNewsScheduleSlotRow>(
                """
                SELECT n.Id AS Id, n.UserId AS UserId
                FROM news n
                INNER JOIN users u ON u.Id = n.UserId AND u.IsEmailVerified = 1 AND u.TimeZoneId IS NULL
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
            .ToListAsync(cancellationToken);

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
            .Select(n => new
            {
                n.SendOnWeekdays,
                n.SendAtTimes,
                n.NextDigestSlotUtc,
                TimeZoneId = db.Users.Where(u => u.Id == n.UserId).Select(u => u.TimeZoneId).FirstOrDefault(),
            })
            .FirstOrDefaultAsync(cancellationToken);

        if (schedule is null || schedule.SendOnWeekdays.Count == 0 || schedule.SendAtTimes.Count == 0)
            return;

        if (schedule.NextDigestSlotUtc != null && schedule.NextDigestSlotUtc > referenceUtcExclusive)
            return; // Already advanced past this slot

        DateTime? next = NewsletterNextRunCalculator.ComputeNextOccurrenceUtcAfter(
            schedule.SendOnWeekdays,
            schedule.SendAtTimes,
            UserTimeZone.Resolve(schedule.TimeZoneId, newsletterTimeZone),
            referenceUtcExclusive);

        if (!next.HasValue)
            return;

        await db.NewsletterSubscriptions
            .Where(n => n.Id == newsId && n.UserId == userId && (n.NextDigestSlotUtc == null || n.NextDigestSlotUtc <= referenceUtcExclusive))
            .ExecuteUpdateAsync(setters => setters.SetProperty(n => n.NextDigestSlotUtc, next.Value), cancellationToken);
    }

    private sealed class DueNewsScheduleSlotRow
    {
        public int Id { get; set; }
        public int UserId { get; set; }
    }
}

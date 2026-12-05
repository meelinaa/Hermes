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
        List<PlannedNewsletterRow> materialized = await (
                from newsletter in db.NewsletterSubscriptions.AsNoTracking()
                where newsletter.IsEnabled
                    && newsletter.NextDigestSlotUtc != null
                    && newsletter.NextDigestSlotUtc < slotEnd
                    && db.Users.Any(user => user.Id == newsletter.UserId && user.IsEmailVerified)
                orderby newsletter.Id
                select new PlannedNewsletterRow(newsletter.Id, newsletter.UserId, newsletter.NextDigestSlotUtc!.Value))
            .ToListAsync(cancellationToken);

        string weekdayLabel = JsonSerializer.Deserialize<string>(JsonSerializer.Serialize(weekday, HermesJsonOptions._forEnums))!;
        string timeLabel = JsonSerializer.Deserialize<string>(JsonSerializer.Serialize(new TimeOnly(hour, minute)))!;
        List<DueNewsScheduleSlotRow> fromJson = await db.Database
            .SqlQueryRaw<DueNewsScheduleSlotRow>(
                SqlStatements.SelectDueNewslettersWithoutPlan,
                new MySqlParameter("weekday", weekdayLabel),
                new MySqlParameter("time", timeLabel))
            .ToListAsync(cancellationToken);

        // Both sources are disjoint (NextDigestSlotUtc set vs. NULL); the dictionary only guards against duplicates.
        Dictionary<int, (NewsletterId NewsId, UserId UserId, DateTime SlotUtc)> merged = new();
        foreach (PlannedNewsletterRow item in materialized)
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

        NewsletterScheduleRow? schedule = await (
                from newsletter in db.NewsletterSubscriptions.AsNoTracking()
                where newsletter.Id == newsId && newsletter.UserId == userId
                select new NewsletterScheduleRow(
                    newsletter.SendOnWeekdays,
                    newsletter.SendAtTimes,
                    newsletter.NextDigestSlotUtc,
                    (from user in db.Users where user.Id == newsletter.UserId select user.TimeZoneId).FirstOrDefault()))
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

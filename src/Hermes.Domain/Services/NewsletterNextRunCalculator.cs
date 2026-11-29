using Hermes.Domain.Enums;

namespace Hermes.Domain.Services;

/// <summary>Computes the next UTC instant for a newsletter digest given weekday/time-of-day rules in a time zone.</summary>
public static class NewsletterNextRunCalculator
{
    /// <summary>
    /// Weekdays repeat weekly, so today plus the next seven civil days always contain the next occurrence
    /// (covers "today is configured but all of today's times have passed").
    /// </summary>
    private const int MAX_DAYS_TO_SCAN = 8;

    /// <summary>
    /// Returns the earliest scheduled send strictly after <paramref name="referenceUtcExclusive"/>.
    /// <list type="bullet">
    /// <item>Local times inside a DST spring-forward gap are shifted forward by the gap length (02:30 → 03:30 in Europe/Berlin).</item>
    /// <item>Ambiguous local times in a DST fall-back overlap resolve to standard time (the second occurrence).</item>
    /// </list>
    /// </summary>
    public static DateTime? ComputeNextOccurrenceUtcAfter(
        IReadOnlyList<Weekdays> weekdays,
        IReadOnlyList<TimeOnly> times,
        TimeZoneInfo zone,
        DateTime referenceUtcExclusive)
    {
        ArgumentNullException.ThrowIfNull(zone);
        if (weekdays.Count == 0 || times.Count == 0)
            throw new ArgumentException("Schedule requires at least one weekday and one send time.");

        // Values from the database have no kind, but they are always UTC.
        DateTime refUtc = referenceUtcExclusive.Kind == DateTimeKind.Local
            ? referenceUtcExclusive.ToUniversalTime()
            : DateTime.SpecifyKind(referenceUtcExclusive, DateTimeKind.Utc);

        DateTime refLocal = TimeZoneInfo.ConvertTimeFromUtc(refUtc, zone);

        for (int dayOffset = 0; dayOffset < MAX_DAYS_TO_SCAN; dayOffset++)
        {
            DateTime civilMidnight = refLocal.Date.AddDays(dayOffset);
            Weekdays wd = WeekdayMapper.ToHermesWeekday(civilMidnight.AddHours(12));
            if (!weekdays.Contains(wd))
                continue;

            DateTime? bestOfDay = null;
            foreach (TimeOnly to in times)
            {
                DateTime utcCandidate = LocalToUtc(civilMidnight + to.ToTimeSpan(), zone);
                if (utcCandidate > refUtc && (bestOfDay is null || utcCandidate < bestOfDay.Value))
                    bestOfDay = utcCandidate;
            }

            // Local days map to strictly increasing UTC ranges, so the first day with a candidate holds the earliest one.
            if (bestOfDay is not null)
                return DateTime.SpecifyKind(bestOfDay.Value, DateTimeKind.Utc);
        }

        return null;
    }

    /// <summary>
    /// Converts a civil local time to UTC without throwing for times that do not exist (DST gap).
    /// A skipped local time is interpreted with the offset in effect before the transition, which moves it
    /// forward by the gap length.
    /// </summary>
    private static DateTime LocalToUtc(DateTime localTime, TimeZoneInfo zone)
    {
        DateTime local = DateTime.SpecifyKind(localTime, DateTimeKind.Unspecified);
        if (!zone.IsInvalidTime(local))
            return TimeZoneInfo.ConvertTimeToUtc(local, zone);

        // DST transitions are never a day apart, so the offset one day earlier is the pre-transition offset.
        TimeSpan offsetBeforeGap = zone.GetUtcOffset(local.AddDays(-1));
        return DateTime.SpecifyKind(local - offsetBeforeGap, DateTimeKind.Utc);
    }
}

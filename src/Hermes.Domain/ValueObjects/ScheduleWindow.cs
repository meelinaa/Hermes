using Hermes.Domain.Exceptions;
using Hermes.Domain.Entities;
using Hermes.Domain.Enums;

namespace Hermes.Domain.ValueObjects;

/// <summary>
/// Digest schedule invariant: at least one weekday, and between one and <see cref="MAX_SEND_TIMES"/> send times.
/// Send times are full minutes, because the scheduler works on minute slots.
/// </summary>
public sealed record ScheduleWindow
{
    /// <summary>Maximum number of send times per subscription. Limits how many mails a single subscription can trigger.</summary>
    public const int MAX_SEND_TIMES = 24;

    public IReadOnlyList<Weekdays> Weekdays { get; }
    public IReadOnlyList<TimeOnly> Times { get; }

    private ScheduleWindow(IReadOnlyList<Weekdays> weekdays, IReadOnlyList<TimeOnly> times)
    {
        Weekdays = weekdays;
        Times = times;
    }

    /// <summary>
    /// Creates a valid schedule: removes duplicates, sorts, and cuts send times to full minutes
    /// (<c>09:00:10</c> and <c>09:00:50</c> are the same slot and count once).
    /// </summary>
    /// <param name="weekdays">The weekdays on which the digest is sent.</param>
    /// <param name="times">The send times per day.</param>
    /// <returns>The validated schedule.</returns>
    /// <exception cref="DomainValidationException">
    /// Thrown when no weekday or send time is given, or when there are more than <see cref="MAX_SEND_TIMES"/> send times.
    /// </exception>
    public static ScheduleWindow EnsureForDigestScheduling(IEnumerable<Weekdays>? weekdays, IEnumerable<TimeOnly>? times)
    {
        List<Weekdays> wd = weekdays is null ? [] : weekdays.Distinct().OrderBy(d => (int)d).ToList();
        List<TimeOnly> tm = times is null ? [] : times.Select(t => new TimeOnly(t.Hour, t.Minute)).Distinct().OrderBy(t => t).ToList();

        if (wd.Count == 0 || tm.Count == 0)
        {
            throw new DomainValidationException("A news digest subscription requires at least one weekday and at least one send time.");
        }

        if (tm.Count > MAX_SEND_TIMES)
            throw new DomainValidationException($"A news digest subscription can have at most {MAX_SEND_TIMES} send times.");

        return new ScheduleWindow(wd, tm);
    }

    /// <summary>
    /// Applies the schedule weekdays and times to the specified newsletter subscription target.
    /// </summary>
    /// <param name="subscription">The newsletter subscription to apply the schedule to.</param>
    public void ApplyToSubscription(NewsletterSubscription subscription)
    {
        ArgumentNullException.ThrowIfNull(subscription);
        subscription.SetSchedule(Weekdays.ToList(), Times.ToList());
    }
}

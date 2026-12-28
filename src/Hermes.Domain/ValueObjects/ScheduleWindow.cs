namespace Hermes.Domain.ValueObjects;

/// <summary>
/// Digest schedule invariant: at least one weekday, and between one and <see cref="NewsletterSubscriptionLimitConstants.MAX_SEND_TIMES"/> send times.
/// Send times are full minutes, because the scheduler works on minute slots.
/// </summary>
public sealed class ScheduleWindow
{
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
    /// Thrown when no weekday or send time is given, or when there are more than <see cref="NewsletterSubscriptionLimitConstants.MAX_SEND_TIMES"/> send times.
    /// </exception>
    public static ScheduleWindow EnsureForDigestScheduling(IEnumerable<Weekdays>? weekdays, IEnumerable<TimeOnly>? times)
    {
        List<Weekdays> wd = weekdays is null ? [] : [.. weekdays.Distinct().OrderBy(d => (int)d)];
        List<TimeOnly> tm = times is null ? [] : [.. times.Select(t => new TimeOnly(t.Hour, t.Minute)).Distinct().OrderBy(t => t)];

        if (wd.Count == 0 || tm.Count == 0)
        {
            throw new DomainValidationException("A news digest subscription requires at least one weekday and at least one send time.");
        }

        if (tm.Count > NewsletterSubscriptionLimitConstants.MAX_SEND_TIMES)
            throw new DomainValidationException($"A news digest subscription can have at most {NewsletterSubscriptionLimitConstants.MAX_SEND_TIMES} send times.");

        return new ScheduleWindow(wd, tm);
    }

    /// <summary>
    /// Applies the schedule weekdays and times to the specified newsletter subscription target.
    /// </summary>
    /// <param name="subscription">The newsletter subscription to apply the schedule to.</param>
    public void ApplyToSubscription(NewsletterSubscription subscription)
    {
        ArgumentNullException.ThrowIfNull(subscription);
        subscription.SetSchedule([.. Weekdays], [.. Times]);
    }
}

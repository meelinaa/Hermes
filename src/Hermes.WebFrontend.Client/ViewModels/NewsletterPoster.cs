namespace Hermes.WebFrontend.Client.ViewModels;

/// <summary>
/// What the poster of one newsletter on the home page shows (Swiss Poster 2.0): the next delivery in large digits, the
/// settings, and a 24-hour clock with a mark for each send time.
/// </summary>
/// <param name="Id">The newsletter.</param>
/// <param name="Number">Its position as two digits, e.g. "01".</param>
/// <param name="Title">The keywords, or a text for none.</param>
/// <param name="IsEnabled">Whether mails are sent.</param>
/// <param name="NextTime">The time of the next delivery in the time zone of the browser, or <see langword="null"/> if there is none.</param>
/// <param name="NextDay">When the next delivery is, e.g. "heute", or why there is none.</param>
/// <param name="Days">The weekdays, e.g. "Mo–Fr".</param>
/// <param name="Times">The send times.</param>
/// <param name="Topics">The categories.</param>
/// <param name="Marks">The send times on the clock, in degrees from midnight at the top.</param>
public sealed record NewsletterPoster(
    int Id,
    string Number,
    string Title,
    bool IsEnabled,
    string? NextTime,
    string NextDay,
    string Days,
    string Times,
    string Topics,
    IReadOnlyList<string> Marks)
{
    private const int MAX_TIMES_SHOWN = 4;

    private static readonly Weekdays[] Workdays = [Weekdays.Monday, Weekdays.Tuesday, Weekdays.Wednesday, Weekdays.Thursday, Weekdays.Friday];

    /// <summary>The large text: the time of the next delivery, "Pause", or a dash if there is none.</summary>
    public string BigText => NextTime ?? (IsEnabled ? "—" : "Pause");

    /// <summary>The line below <see cref="BigText"/>.</summary>
    public string Caption => NextTime is not null ? Texts.PosterNextDelivery.With(NextDay) : IsEnabled ? NextDay : Texts.PosterNoDelivery;

    /// <summary>The settings of the newsletter. Saving or going back returns to the home page.</summary>
    public string Href => $"{WebsitePathConstants.NEWS_SETTINGS}/{Id}?from=home";

    /// <summary>
    /// Creates the poster of a newsletter.
    /// </summary>
    /// <param name="newsletter">The newsletter.</param>
    /// <param name="position">Its position in the list, starting with 1.</param>
    /// <param name="now">The current time.</param>
    /// <param name="timeZone">The time zone of the browser.</param>
    /// <returns>The poster.</returns>
    public static NewsletterPoster Create(NewsSubscriptionDto newsletter, int position, DateTimeOffset now, TimeZoneInfo timeZone)
    {
        ArgumentNullException.ThrowIfNull(newsletter);
        (string? nextTime, string nextDay) = DescribeNextDelivery(newsletter, now, timeZone);
        return new NewsletterPoster(
            newsletter.Id,
            position.ToString("00", CultureInfo.InvariantCulture),
            NewsSettingsViewModel.TitleFor(newsletter),
            newsletter.IsEnabled,
            nextTime,
            nextDay,
            FormatDays(newsletter.SendOnWeekdays),
            FormatTimes(newsletter.SendAtTimes),
            newsletter.Category is { Count: > 0 } ? NewsSettingsViewModel.FormatCategories(newsletter) : Texts.AllCategories,
            newsletter.SendAtTimes
                .Distinct()
                .Order()
                .Select(time => (time.ToTimeSpan().TotalMinutes / 4).ToString("0.##", CultureInfo.InvariantCulture))
                .ToList());
    }

    private static (string? Time, string Day) DescribeNextDelivery(NewsSubscriptionDto newsletter, DateTimeOffset now, TimeZoneInfo timeZone)
    {
        if (!newsletter.IsEnabled)
            return (null, Texts.Paused);
        if (newsletter.NextDeliveryUtc is not DateTime nextUtc)
            return (null, Texts.PosterNoDate);

        DateTime next = TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(nextUtc, DateTimeKind.Utc), timeZone);
        int days = next.Date.Subtract(TimeZoneInfo.ConvertTime(now, timeZone).Date).Days;
        string day = days switch
        {
            <= 0 => Texts.PosterToday,
            1 => Texts.PosterTomorrow,
            _ => $"{NewsLabels.ShortWeekday(next.DayOfWeek)} {next.ToString(Texts.PosterDateFormat, CultureInfo.InvariantCulture)}",
        };
        return (next.ToString("HH:mm", CultureInfo.InvariantCulture), day);
    }

    private static string FormatDays(IReadOnlyCollection<Weekdays> days)
    {
        if (days.Count == 0)
            return Texts.PosterDaysNone;
        if (days.Distinct().Count() == 7)
            return Texts.PosterDaysDaily;
        if (days.Distinct().Order().SequenceEqual(Workdays))
            return Texts.PosterDaysWorkdays;
        return string.Join(", ", days.Distinct().Order().Select(NewsLabels.ShortWeekday));
    }

    private static string FormatTimes(IReadOnlyCollection<TimeOnly> times)
    {
        List<string> sorted = times.Distinct().Order().Select(time => time.ToString("HH:mm", CultureInfo.InvariantCulture)).ToList();
        if (sorted.Count == 0)
            return Texts.PosterTimesNone;
        return sorted.Count <= MAX_TIMES_SHOWN
            ? string.Join(" · ", sorted)
            : Texts.PosterTimesMore.With(string.Join(" · ", sorted.Take(MAX_TIMES_SHOWN - 1)), sorted.Count - MAX_TIMES_SHOWN + 1);
    }
}

using System.Globalization;
using Hermes.WebFrontend.Client.ApiModels;
using Hermes.WebFrontend.Client.ApiModels.Enums;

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
    public string Caption => NextTime is not null ? $"nächste Zustellung {NextDay}" : IsEnabled ? NextDay : "keine Zustellung";

    /// <summary>The settings of the newsletter. Saving or going back returns to the home page.</summary>
    public string Href => $"/news-settings/{Id}?from=home";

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
            newsletter.Category is { Count: > 0 } ? NewsSettingsViewModel.FormatCategories(newsletter) : "Alle Kategorien",
            newsletter.SendAtTimes
                .Distinct()
                .Order()
                .Select(time => (time.ToTimeSpan().TotalMinutes / 4).ToString("0.##", CultureInfo.InvariantCulture))
                .ToList());
    }

    private static (string? Time, string Day) DescribeNextDelivery(NewsSubscriptionDto newsletter, DateTimeOffset now, TimeZoneInfo timeZone)
    {
        if (!newsletter.IsEnabled)
            return (null, "pausiert");
        if (newsletter.NextDeliveryUtc is not DateTime nextUtc)
            return (null, "kein Termin");

        DateTime next = TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(nextUtc, DateTimeKind.Utc), timeZone);
        int days = next.Date.Subtract(TimeZoneInfo.ConvertTime(now, timeZone).Date).Days;
        string day = days switch
        {
            <= 0 => "heute",
            1 => "morgen",
            _ => $"{ShortDay(next.DayOfWeek)} {next.Day.ToString(CultureInfo.InvariantCulture)}.{next.Month.ToString(CultureInfo.InvariantCulture)}.",
        };
        return (next.ToString("HH:mm", CultureInfo.InvariantCulture), day);
    }

    private static string FormatDays(IReadOnlyCollection<Weekdays> days)
    {
        if (days.Count == 0)
            return "keine Tage";
        if (days.Distinct().Count() == 7)
            return "täglich";
        if (days.Distinct().Order().SequenceEqual(Workdays))
            return "Mo–Fr";
        return string.Join(", ", days.Distinct().Order().Select(NewsSettingsViewModel.ShortWeekday));
    }

    private static string FormatTimes(IReadOnlyCollection<TimeOnly> times)
    {
        List<string> sorted = times.Distinct().Order().Select(time => time.ToString("HH:mm", CultureInfo.InvariantCulture)).ToList();
        if (sorted.Count == 0)
            return "keine Uhrzeit";
        return sorted.Count <= MAX_TIMES_SHOWN
            ? string.Join(" · ", sorted)
            : $"{string.Join(" · ", sorted.Take(MAX_TIMES_SHOWN - 1))} und {(sorted.Count - MAX_TIMES_SHOWN + 1).ToString(CultureInfo.InvariantCulture)} weitere";
    }

    /// <summary>
    /// Returns the German short name of a weekday. The app does not rely on the culture data of the browser.
    /// </summary>
    internal static string ShortDay(DayOfWeek day) => day switch
    {
        DayOfWeek.Monday => "Mo",
        DayOfWeek.Tuesday => "Di",
        DayOfWeek.Wednesday => "Mi",
        DayOfWeek.Thursday => "Do",
        DayOfWeek.Friday => "Fr",
        DayOfWeek.Saturday => "Sa",
        _ => "So",
    };
}

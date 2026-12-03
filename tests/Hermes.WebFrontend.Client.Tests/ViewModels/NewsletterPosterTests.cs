using Hermes.WebFrontend.Client.ApiModels;
using Hermes.WebFrontend.Client.ApiModels.Enums;
using Hermes.WebFrontend.Client.ViewModels;
using Xunit;

namespace Hermes.WebFrontend.Client.Tests.ViewModels;

/// <summary>
/// What a poster on the home page shows for one newsletter (<see cref="NewsletterPoster"/>).
/// </summary>
public sealed class NewsletterPosterTests
{
    private static readonly TimeZoneInfo Berlin = TimeZoneInfo.FindSystemTimeZoneById("Europe/Berlin");
    private static readonly TimeZoneInfo NewYork = TimeZoneInfo.FindSystemTimeZoneById("America/New_York");

    /// <summary>Thursday, 3 December 2026, 10:00 in Berlin</summary>
    private static readonly DateTimeOffset Now = new(2026, 12, 3, 9, 0, 0, TimeSpan.Zero);

    /// <summary>
    /// The next delivery is shown in the time zone of the browser. Whether it is today depends on the date there, too.
    /// </summary>
    [Theory]
    [InlineData("2026-12-03T17:30:00Z", "Europe/Berlin", "18:30", "heute")]
    [InlineData("2026-12-04T06:00:00Z", "Europe/Berlin", "07:00", "morgen")]
    [InlineData("2026-12-05T08:00:00Z", "Europe/Berlin", "09:00", "Sa 5.12.")]
    [InlineData("2026-12-07T08:00:00Z", "Europe/Berlin", "09:00", "Mo 7.12.")]
    [InlineData("2026-12-03T23:30:00Z", "Europe/Berlin", "00:30", "morgen")]
    [InlineData("2026-12-03T23:30:00Z", "America/New_York", "18:30", "heute")]
    [InlineData("2027-01-10T08:00:00Z", "Europe/Berlin", "09:00", "So 10.1.")]
    // The clock of the browser can be ahead of the one of the server.
    [InlineData("2026-12-02T17:30:00Z", "Europe/Berlin", "18:30", "heute")]
    public void Create_Should_ShowNextDelivery_InTimeZoneOfBrowser(string nextUtc, string timeZone, string time, string day)
    {
        NewsSubscriptionDto newsletter = Newsletter();
        newsletter.NextDeliveryUtc = DateTime.Parse(nextUtc, null, System.Globalization.DateTimeStyles.AdjustToUniversal);

        NewsletterPoster poster = NewsletterPoster.Create(newsletter, 1, Now, TimeZoneInfo.FindSystemTimeZoneById(timeZone));

        Assert.Equal((time, day), (poster.NextTime, poster.NextDay));
        Assert.Equal((time, $"nächste Zustellung {day}"), (poster.BigText, poster.Caption));
    }

    /// <summary>
    /// The API sends UTC, but the value may arrive without a kind. Summer time is taken into account: on 29 March 2026,
    /// 01:30 UTC is 03:30 in Berlin.
    /// </summary>
    [Fact]
    public void Create_Should_TreatNextDeliveryAsUtc_WithSummerTime()
    {
        NewsSubscriptionDto newsletter = Newsletter();
        newsletter.NextDeliveryUtc = new DateTime(2026, 3, 29, 1, 30, 0, DateTimeKind.Unspecified);

        NewsletterPoster poster = NewsletterPoster.Create(newsletter, 1, new DateTimeOffset(2026, 3, 28, 22, 0, 0, TimeSpan.Zero), Berlin);

        Assert.Equal(("03:30", "morgen"), (poster.NextTime, poster.NextDay));
    }

    /// <summary>
    /// Shortly after midnight in Berlin, it is still the day before in UTC. "Today" means the date in the browser.
    /// </summary>
    [Fact]
    public void Create_Should_UseDateOfBrowser_ForToday()
    {
        NewsSubscriptionDto newsletter = Newsletter();
        newsletter.NextDeliveryUtc = new DateTime(2026, 12, 4, 6, 0, 0, DateTimeKind.Utc);

        NewsletterPoster poster = NewsletterPoster.Create(newsletter, 1, new DateTimeOffset(2026, 12, 3, 23, 30, 0, TimeSpan.Zero), Berlin);

        Assert.Equal(("07:00", "heute"), (poster.NextTime, poster.NextDay));
    }

    [Fact]
    public void Create_Should_ShowNoTime_When_NewsletterIsPaused()
    {
        NewsSubscriptionDto newsletter = Newsletter();
        newsletter.IsEnabled = false;
        newsletter.NextDeliveryUtc = new DateTime(2026, 12, 4, 6, 0, 0, DateTimeKind.Utc);

        NewsletterPoster poster = NewsletterPoster.Create(newsletter, 1, Now, Berlin);

        Assert.Equal((null, "pausiert", false), (poster.NextTime, poster.NextDay, poster.IsEnabled));
        Assert.Equal(("Pause", "keine Zustellung"), (poster.BigText, poster.Caption));
    }

    [Fact]
    public void Create_Should_ShowNoTime_When_ApiKnowsNone()
    {
        NewsletterPoster poster = NewsletterPoster.Create(Newsletter(), 1, Now, NewYork);

        Assert.Equal((null, "kein Termin"), (poster.NextTime, poster.NextDay));
        Assert.Equal(("—", "kein Termin"), (poster.BigText, poster.Caption));
    }

    [Fact]
    public void Create_Should_DescribeNewsletter()
    {
        NewsSubscriptionDto newsletter = Newsletter();
        newsletter.NextDeliveryUtc = new DateTime(2026, 12, 3, 17, 30, 0, DateTimeKind.Utc);

        NewsletterPoster poster = NewsletterPoster.Create(newsletter, 7, Now, Berlin);

        Assert.Equal(7, poster.Id);
        Assert.Equal("07", poster.Number);
        Assert.Equal("KI, Energie", poster.Title);
        Assert.Equal("Wirtschaft, Technologie", poster.Topics);
        Assert.Equal("/news-settings/7?from=home", poster.Href);
    }

    [Fact]
    public void Create_Should_UseTexts_When_NewsletterHasNoFilters()
    {
        NewsletterPoster poster = NewsletterPoster.Create(new NewsSubscriptionDto { Id = 3 }, 12, Now, Berlin);

        Assert.Equal(("12", "Ohne Schlagworte", "Alle Kategorien", "keine Tage", "keine Uhrzeit"),
            (poster.Number, poster.Title, poster.Topics, poster.Days, poster.Times));
        Assert.Empty(poster.Marks);
    }

    [Theory]
    [InlineData(new[] { Weekdays.Friday, Weekdays.Monday, Weekdays.Friday }, "Mo, Fr")]
    [InlineData(new[] { Weekdays.Friday, Weekdays.Thursday, Weekdays.Wednesday, Weekdays.Tuesday, Weekdays.Monday }, "Mo–Fr")]
    [InlineData(new[] { Weekdays.Monday, Weekdays.Tuesday, Weekdays.Wednesday, Weekdays.Thursday, Weekdays.Friday, Weekdays.Saturday }, "Mo, Di, Mi, Do, Fr, Sa")]
    [InlineData(new[] { Weekdays.Sunday, Weekdays.Saturday, Weekdays.Friday, Weekdays.Thursday, Weekdays.Wednesday, Weekdays.Tuesday, Weekdays.Monday }, "täglich")]
    public void Create_Should_SummarizeWeekdays(Weekdays[] days, string expected)
    {
        NewsletterPoster poster = NewsletterPoster.Create(new NewsSubscriptionDto { SendOnWeekdays = [.. days] }, 1, Now, Berlin);

        Assert.Equal(expected, poster.Days);
    }

    [Theory]
    [InlineData(new[] { "18:30", "07:00", "07:00" }, "07:00 · 18:30")]
    [InlineData(new[] { "10:00", "09:00", "08:00", "07:00" }, "07:00 · 08:00 · 09:00 · 10:00")]
    [InlineData(new[] { "12:00", "11:00", "10:00", "09:00", "08:00", "07:00" }, "07:00 · 08:00 · 09:00 und 3 weitere")]
    public void Create_Should_ListSendTimes_AndShortenLongLists(string[] times, string expected)
    {
        NewsSubscriptionDto newsletter = new() { SendAtTimes = [.. times.Select(time => TimeOnly.Parse(time, System.Globalization.CultureInfo.InvariantCulture))] };

        Assert.Equal(expected, NewsletterPoster.Create(newsletter, 1, Now, Berlin).Times);
    }

    /// <summary>
    /// Each send time is one mark on the clock: midnight at the top, 6:00 on the right, a quarter of a degree per minute.
    /// </summary>
    [Fact]
    public void Create_Should_PlaceSendTimesOnClock()
    {
        NewsSubscriptionDto newsletter = new()
        {
            SendAtTimes = [new TimeOnly(18, 30), new TimeOnly(0, 0), new TimeOnly(6, 0), new TimeOnly(23, 59), new TimeOnly(6, 0)],
        };

        Assert.Equal(["0", "90", "277.5", "359.75"], NewsletterPoster.Create(newsletter, 1, Now, Berlin).Marks);
    }

    private static NewsSubscriptionDto Newsletter() => new()
    {
        Id = 7,
        Keywords = ["KI", "Energie"],
        Category = [NewsCategory.Technology, NewsCategory.Business],
        SendOnWeekdays = [Weekdays.Friday, Weekdays.Monday],
        SendAtTimes = [new TimeOnly(18, 30), new TimeOnly(7, 0)],
    };
}

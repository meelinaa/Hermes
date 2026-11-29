using System.ComponentModel.DataAnnotations;
using Hermes.Application.Options.Newsletter;
using Xunit;

namespace Hermes.UnitTests.Application.Configuration;

/// <summary>
/// Verifies the newsletter options. Both hosts validate them on startup.
/// </summary>
public sealed class NewsletterOptionsTests
{
    /// <summary>
    /// Tests that an unknown time zone stops the host (M10). With a fallback to the time zone of the computer, the API and
    /// the worker could use different ones.
    /// </summary>
    [Theory]
    [InlineData("Europe/Berlin", true)]
    [InlineData("UTC", true)]
    [InlineData("Europe/Berlinn", false)]
    [InlineData(" ", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void TimeZoneId_Should_BeKnown(string? timeZoneId, bool isValid)
    {
        NewsletterOptions options = new() { TimeZoneId = timeZoneId! };

        Assert.Equal(isValid, Validator.TryValidateObject(options, new ValidationContext(options), [], validateAllProperties: true));
        if (!isValid && !string.IsNullOrWhiteSpace(timeZoneId))
            Assert.Throws<TimeZoneNotFoundException>(options.GetTimeZone);
    }

    /// <summary>
    /// Tests that the default is German time, including summer time.
    /// </summary>
    [Fact]
    public void GetTimeZone_Should_ReturnGermanTimeByDefault()
    {
        TimeZoneInfo timeZone = new NewsletterOptions().GetTimeZone();

        Assert.Equal(TimeSpan.FromHours(1), timeZone.GetUtcOffset(new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc)));
        Assert.Equal(TimeSpan.FromHours(2), timeZone.GetUtcOffset(new DateTime(2026, 7, 1, 0, 0, 0, DateTimeKind.Utc)));
    }
}

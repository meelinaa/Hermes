using Hermes.Domain.Enums;
using Hermes.Domain.Services;
using Xunit;

namespace Hermes.UnitTests.Domain.Services;

/// <summary>
/// Contains unit tests for <see cref="NewsletterNextRunCalculator"/>,
/// verifying UTC slot calculations over weekdays, time offsets, timezone boundaries, and DST transitions.
/// </summary>
public sealed class NewsletterNextRunCalculatorTests
{
    private static readonly TimeZoneInfo _berlinZone = TimeZoneInfo.FindSystemTimeZoneById(
        OperatingSystem.IsWindows() ? "W. Europe Standard Time" : "Europe/Berlin");

    /// <summary>
    /// Tests that <see cref="NewsletterNextRunCalculator.ComputeNextOccurrenceUtcAfter"/> calculates the next slot
    /// on the same day if a later configured time exists.
    /// </summary>
    [Fact]
    public void ComputeNextOccurrenceUtcAfter_Should_ReturnLaterTimeOnSameDay_WhenAvailable()
    {
        // Arrange
        Weekdays[] weekdays = [Weekdays.Monday];
        TimeOnly[] times = [new TimeOnly(8, 0), new TimeOnly(18, 0)];

        // Monday 08:00 Berlin (06:00 UTC in summer)
        DateTime monday8AmBerlinUtc = new(2026, 8, 17, 6, 0, 0, DateTimeKind.Utc);

        // Act
        DateTime? nextOccurrence = NewsletterNextRunCalculator.ComputeNextOccurrenceUtcAfter(
            weekdays, times, _berlinZone, monday8AmBerlinUtc);

        // Assert (Expect same day at 18:00 Berlin = 16:00 UTC)
        Assert.NotNull(nextOccurrence);
        DateTime expectedUtc = new(2026, 8, 17, 16, 0, 0, DateTimeKind.Utc);
        Assert.Equal(expectedUtc, nextOccurrence.Value);
        Assert.Equal(DateTimeKind.Utc, nextOccurrence.Value.Kind);
    }

    /// <summary>
    /// Tests that <see cref="NewsletterNextRunCalculator.ComputeNextOccurrenceUtcAfter"/> jumps to the next configured weekday
    /// when all configured times for the reference day have already passed.
    /// </summary>
    [Fact]
    public void ComputeNextOccurrenceUtcAfter_Should_AdvanceToNextConfiguredWeekday_WhenAllTodayTimesPassed()
    {
        // Arrange
        Weekdays[] weekdays = [Weekdays.Monday, Weekdays.Thursday];
        TimeOnly[] times = [new TimeOnly(9, 0)];

        // Monday 10:00 Berlin (08:00 UTC) -> Past today's 09:00 slot
        DateTime monday10AmBerlinUtc = new(2026, 8, 17, 8, 0, 0, DateTimeKind.Utc);

        // Act
        DateTime? nextOccurrence = NewsletterNextRunCalculator.ComputeNextOccurrenceUtcAfter(
            weekdays, times, _berlinZone, monday10AmBerlinUtc);

        // Assert (Expect Thursday Aug 20 at 09:00 Berlin = 07:00 UTC)
        Assert.NotNull(nextOccurrence);
        DateTime expectedUtc = new(2026, 8, 20, 7, 0, 0, DateTimeKind.Utc);
        Assert.Equal(expectedUtc, nextOccurrence.Value);
    }

    /// <summary>
    /// Tests that a reference without a kind is treated as UTC (L22). Values from the database have no kind. If they were
    /// treated as local time, the result would depend on the time zone of the computer.
    /// </summary>
    [Fact]
    public void ComputeNextOccurrenceUtcAfter_Should_TreatReferenceWithoutKindAsUtc()
    {
        // Arrange: every minute, so each reference has its own result
        TimeOnly[] times = [.. Enumerable.Range(0, 1440).Select(minute => new TimeOnly(minute / 60, minute % 60))];
        DateTime utc = new(2026, 8, 18, 10, 0, 0, DateTimeKind.Utc);

        // Act
        DateTime?[] results =
        [
            .. new[] { utc, DateTime.SpecifyKind(utc, DateTimeKind.Unspecified), utc.ToLocalTime() }
                .Select(reference => NewsletterNextRunCalculator.ComputeNextOccurrenceUtcAfter(
                    Enum.GetValues<Weekdays>(), times, _berlinZone, reference))
        ];

        // Assert
        Assert.All(results, result => Assert.Equal(utc.AddMinutes(1), result));
    }

    /// <summary>
    /// Tests that <see cref="NewsletterNextRunCalculator.ComputeNextOccurrenceUtcAfter"/> crosses month and year boundaries correctly.
    /// </summary>
    [Fact]
    public void ComputeNextOccurrenceUtcAfter_Should_CrossYearBoundary()
    {
        // Arrange: Subscription runs on Fridays
        Weekdays[] weekdays = [Weekdays.Friday];
        TimeOnly[] times = [new TimeOnly(8, 0)];

        // Thursday Dec 31, 2026 23:00 UTC
        DateTime newYearsEveUtc = new(2026, 12, 31, 23, 0, 0, DateTimeKind.Utc);

        // Act
        DateTime? nextOccurrence = NewsletterNextRunCalculator.ComputeNextOccurrenceUtcAfter(
            weekdays, times, _berlinZone, newYearsEveUtc);

        // Assert (Friday Jan 1, 2027 at 08:00 Berlin = 07:00 UTC in standard time)
        Assert.NotNull(nextOccurrence);
        DateTime expectedUtc = new(2027, 1, 1, 7, 0, 0, DateTimeKind.Utc);
        Assert.Equal(expectedUtc, nextOccurrence.Value);
    }

    /// <summary>
    /// Tests that a send time inside the spring-forward gap (02:30 does not exist on 2027-03-28 in Berlin)
    /// is shifted forward by the gap length instead of throwing.
    /// </summary>
    [Fact]
    public void ComputeNextOccurrenceUtcAfter_Should_ShiftForwardByGap_When_SendTimeFallsInSpringForwardGap()
    {
        // Arrange: Saturday 2027-03-27 12:00 UTC, next day is the last Sunday of March (DST starts 02:00 → 03:00)
        DateTime saturdayUtc = new(2027, 3, 27, 12, 0, 0, DateTimeKind.Utc);

        // Act
        DateTime? nextOccurrence = NewsletterNextRunCalculator.ComputeNextOccurrenceUtcAfter(
            [Weekdays.Sunday], [new TimeOnly(2, 30)], _berlinZone, saturdayUtc);

        // Assert (02:30 CET offset before the gap → 01:30 UTC = 03:30 CEST)
        Assert.Equal(new DateTime(2027, 3, 28, 1, 30, 0, DateTimeKind.Utc), nextOccurrence);
    }

    /// <summary>
    /// Tests the original failure: a schedule containing a gap time crashed on every call, because the
    /// calculator always scanned 400 days and therefore always reached the next March transition.
    /// </summary>
    [Fact]
    public void ComputeNextOccurrenceUtcAfter_Should_NotThrow_When_ScheduleHasGapTimeAndTransitionIsMonthsAway()
    {
        // Arrange: Monday 2026-11-30, DST transition is in March 2027
        DateTime mondayUtc = new(2026, 11, 30, 0, 0, 0, DateTimeKind.Utc);

        // Act
        DateTime? nextOccurrence = NewsletterNextRunCalculator.ComputeNextOccurrenceUtcAfter(
            [Weekdays.Sunday], [new TimeOnly(2, 30)], _berlinZone, mondayUtc);

        // Assert (Sunday 2026-12-06 02:30 CET = 01:30 UTC)
        Assert.Equal(new DateTime(2026, 12, 6, 1, 30, 0, DateTimeKind.Utc), nextOccurrence);
    }

    /// <summary>
    /// Tests that an ambiguous local time in the fall-back overlap (02:30 occurs twice on 2026-10-25 in Berlin)
    /// resolves deterministically to standard time.
    /// </summary>
    [Fact]
    public void ComputeNextOccurrenceUtcAfter_Should_ResolveToStandardTime_When_LocalTimeIsAmbiguous()
    {
        // Arrange: Saturday 2026-10-24 12:00 UTC, next day is the last Sunday of October (03:00 → 02:00)
        DateTime saturdayUtc = new(2026, 10, 24, 12, 0, 0, DateTimeKind.Utc);

        // Act
        DateTime? nextOccurrence = NewsletterNextRunCalculator.ComputeNextOccurrenceUtcAfter(
            [Weekdays.Sunday], [new TimeOnly(2, 30)], _berlinZone, saturdayUtc);

        // Assert (02:30 CET = 01:30 UTC)
        Assert.Equal(new DateTime(2026, 10, 25, 1, 30, 0, DateTimeKind.Utc), nextOccurrence);
    }

    /// <summary>
    /// Tests that when only today's weekday is configured and its time has passed, the same weekday next week is returned
    /// (upper bound of the scan window).
    /// </summary>
    [Fact]
    public void ComputeNextOccurrenceUtcAfter_Should_WrapSevenDays_When_OnlyTodayConfiguredAndTimePassed()
    {
        // Arrange: Monday 2026-08-17 10:00 Berlin (08:00 UTC), schedule Monday 09:00
        DateTime monday10AmBerlinUtc = new(2026, 8, 17, 8, 0, 0, DateTimeKind.Utc);

        // Act
        DateTime? nextOccurrence = NewsletterNextRunCalculator.ComputeNextOccurrenceUtcAfter(
            [Weekdays.Monday], [new TimeOnly(9, 0)], _berlinZone, monday10AmBerlinUtc);

        // Assert (Monday 2026-08-24 09:00 Berlin = 07:00 UTC)
        Assert.Equal(new DateTime(2026, 8, 24, 7, 0, 0, DateTimeKind.Utc), nextOccurrence);
    }

    /// <summary>
    /// Tests that <see cref="NewsletterNextRunCalculator.ComputeNextOccurrenceUtcAfter"/> throws <see cref="ArgumentNullException"/>
    /// when the time zone is null.
    /// </summary>
    [Fact]
    public void ComputeNextOccurrenceUtcAfter_Should_ThrowArgumentNullException_WhenZoneIsNull()
    {
        // Act & Assert
        Assert.Throws<ArgumentNullException>(() =>
            NewsletterNextRunCalculator.ComputeNextOccurrenceUtcAfter(
                [Weekdays.Monday],
                [new TimeOnly(8, 0)],
                null!,
                DateTime.UtcNow));
    }

    /// <summary>
    /// Tests a time zone that is 5.5 hours ahead of UTC, where it is already the next day.
    /// </summary>
    [Fact]
    public void ComputeNextOccurrenceUtcAfter_Should_HandleHalfHours()
    {
        // Arrange: in India, it is Monday, 01:30
        DateTime sundayEvening = new(2026, 12, 6, 20, 0, 0, DateTimeKind.Utc);

        // Act
        DateTime? next = NewsletterNextRunCalculator.ComputeNextOccurrenceUtcAfter(
            [Weekdays.Monday], [new TimeOnly(2, 0)], TimeZoneInfo.FindSystemTimeZoneById("Asia/Kolkata"), sundayEvening);

        // Assert
        Assert.Equal(sundayEvening.AddMinutes(30), next);
    }

    /// <summary>
    /// Tests that <see cref="NewsletterNextRunCalculator.ComputeNextOccurrenceUtcAfter"/> throws <see cref="ArgumentException"/>
    /// when weekdays or times are empty.
    /// </summary>
    [Fact]
    public void ComputeNextOccurrenceUtcAfter_Should_ThrowArgumentException_WhenWeekdaysOrTimesEmpty()
    {
        // Act & Assert
        Assert.Throws<ArgumentException>(() =>
            NewsletterNextRunCalculator.ComputeNextOccurrenceUtcAfter(
                [],
                [new TimeOnly(8, 0)],
                _berlinZone,
                DateTime.UtcNow));

        Assert.Throws<ArgumentException>(() =>
            NewsletterNextRunCalculator.ComputeNextOccurrenceUtcAfter(
                [Weekdays.Monday],
                [],
                _berlinZone,
                DateTime.UtcNow));
    }
}

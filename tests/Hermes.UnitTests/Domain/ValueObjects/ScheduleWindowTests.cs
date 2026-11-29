using Hermes.Domain.Entities;
using Hermes.Domain.Enums;
using Hermes.Domain.Exceptions;
using Hermes.Domain.ValueObjects;
using Xunit;

namespace Hermes.UnitTests.Domain.ValueObjects;

/// <summary>
/// Contains unit tests for the <see cref="ScheduleWindow"/> value object,
/// testing scheduling invariants, collection sanitization, and application to domain entities.
/// </summary>
public sealed class ScheduleWindowTests
{
    /// <summary>
    /// Tests that <see cref="ScheduleWindow.EnsureForDigestScheduling"/> deduplicates and sorts weekdays and times.
    /// </summary>
    [Fact]
    public void EnsureForDigestScheduling_Should_ReturnDistinctAndSortedCollections()
    {
        // Arrange
        List<Weekdays> days = [Weekdays.Sunday, Weekdays.Monday, Weekdays.Monday, Weekdays.Saturday];
        List<TimeOnly> times = [new TimeOnly(12, 0), new TimeOnly(8, 0), new TimeOnly(12, 0)];

        // Act
        ScheduleWindow result = ScheduleWindow.EnsureForDigestScheduling(days, times);

        // Assert
        Assert.Equal([Weekdays.Monday, Weekdays.Saturday, Weekdays.Sunday], result.Weekdays);
        Assert.Equal([new TimeOnly(8, 0), new TimeOnly(12, 0)], result.Times);
    }

    /// <summary>
    /// Tests that <see cref="ScheduleWindow.EnsureForDigestScheduling"/> throws a <see cref="DomainValidationException"/>
    /// when the weekdays collection is null.
    /// </summary>
    [Fact]
    public void EnsureForDigestScheduling_Should_ThrowDomainValidationException_WhenWeekdaysIsNull()
    {
        // Arrange
        List<TimeOnly> times = [new TimeOnly(8, 0)];

        // Act & Assert
        DomainValidationException ex = Assert.Throws<DomainValidationException>(() => ScheduleWindow.EnsureForDigestScheduling(null, times));
        Assert.Contains("requires at least one weekday", ex.Message);
    }

    /// <summary>
    /// Tests that <see cref="ScheduleWindow.EnsureForDigestScheduling"/> throws a <see cref="DomainValidationException"/>
    /// when the times collection is null.
    /// </summary>
    [Fact]
    public void EnsureForDigestScheduling_Should_ThrowDomainValidationException_WhenTimesIsNull()
    {
        // Arrange
        List<Weekdays> days = [Weekdays.Monday];

        // Act & Assert
        DomainValidationException ex = Assert.Throws<DomainValidationException>(() => ScheduleWindow.EnsureForDigestScheduling(days, null));
        Assert.Contains("requires at least one weekday", ex.Message);
    }

    /// <summary>
    /// Tests that <see cref="ScheduleWindow.EnsureForDigestScheduling"/> throws a <see cref="DomainValidationException"/>
    /// when the weekdays collection is empty.
    /// </summary>
    [Fact]
    public void EnsureForDigestScheduling_Should_ThrowDomainValidationException_WhenWeekdaysIsEmpty()
    {
        // Arrange
        List<Weekdays> days = [];
        List<TimeOnly> times = [new TimeOnly(8, 0)];

        // Act & Assert
        DomainValidationException ex = Assert.Throws<DomainValidationException>(() => ScheduleWindow.EnsureForDigestScheduling(days, times));
        Assert.Contains("requires at least one weekday", ex.Message);
    }

    /// <summary>
    /// Tests that <see cref="ScheduleWindow.EnsureForDigestScheduling"/> throws a <see cref="DomainValidationException"/>
    /// when the times collection is empty.
    /// </summary>
    [Fact]
    public void EnsureForDigestScheduling_Should_ThrowDomainValidationException_WhenTimesIsEmpty()
    {
        // Arrange
        List<Weekdays> days = [Weekdays.Monday];
        List<TimeOnly> times = [];

        // Act & Assert
        DomainValidationException ex = Assert.Throws<DomainValidationException>(() => ScheduleWindow.EnsureForDigestScheduling(days, times));
        Assert.Contains("requires at least one weekday", ex.Message);
    }

    /// <summary>
    /// Tests that send times within the same minute count once, because the scheduler works on minute slots (H5).
    /// </summary>
    [Fact]
    public void EnsureForDigestScheduling_Should_MergeTimes_When_TheyFallIntoTheSameMinute()
    {
        // Arrange
        List<TimeOnly> times = [new TimeOnly(9, 0, 50), new TimeOnly(9, 0, 10), new TimeOnly(9, 0), new TimeOnly(9, 1, 59, 999)];

        // Act
        ScheduleWindow result = ScheduleWindow.EnsureForDigestScheduling([Weekdays.Monday], times);

        // Assert
        Assert.Equal([new TimeOnly(9, 0), new TimeOnly(9, 1)], result.Times);
    }

    /// <summary>
    /// Tests that the maximum number of send times is accepted, even if the input also contains duplicates (H5).
    /// </summary>
    [Fact]
    public void EnsureForDigestScheduling_Should_AcceptMaximumSendTimes_When_DuplicatesAreIgnored()
    {
        // Arrange
        List<TimeOnly> times = Enumerable.Range(0, ScheduleWindow.MAX_SEND_TIMES).Select(minute => new TimeOnly(8, minute)).ToList();
        times.AddRange(times.Select(time => time.Add(TimeSpan.FromSeconds(30))).ToList());

        // Act
        ScheduleWindow result = ScheduleWindow.EnsureForDigestScheduling([Weekdays.Monday], times);

        // Assert
        Assert.Equal(ScheduleWindow.MAX_SEND_TIMES, result.Times.Count);
    }

    /// <summary>
    /// Tests that more than the maximum number of send times is rejected (H5).
    /// </summary>
    [Fact]
    public void EnsureForDigestScheduling_Should_Throw_When_TooManySendTimes()
    {
        // Arrange
        IEnumerable<TimeOnly> times = Enumerable.Range(0, ScheduleWindow.MAX_SEND_TIMES + 1).Select(minute => new TimeOnly(8, minute));

        // Act & Assert
        DomainValidationException ex = Assert.Throws<DomainValidationException>(
            () => ScheduleWindow.EnsureForDigestScheduling([Weekdays.Monday], times));
        Assert.Contains($"at most {ScheduleWindow.MAX_SEND_TIMES}", ex.Message);
    }

    /// <summary>
    /// Tests that <see cref="ScheduleWindow.ApplyToSubscription"/> assigns the configured weekdays and times to a newsletter subscription entity.
    /// </summary>
    [Fact]
    public void ApplyToSubscription_Should_UpdateSubscriptionCollections()
    {
        // Arrange
        List<Weekdays> days = [Weekdays.Friday];
        List<TimeOnly> times = [new TimeOnly(18, 0)];
        ScheduleWindow sut = ScheduleWindow.EnsureForDigestScheduling(days, times);
        NewsletterSubscription sub = NewsletterSubscription.CreateForUser(new UserId(1));

        // Act
        sut.ApplyToSubscription(sub);

        // Assert
        Assert.Equal(days, sub.SendOnWeekdays);
        Assert.Equal(times, sub.SendAtTimes);
    }

    /// <summary>
    /// Tests that <see cref="ScheduleWindow.ApplyToSubscription"/> throws an <see cref="ArgumentNullException"/>
    /// when the target subscription is null.
    /// </summary>
    [Fact]
    public void ApplyToSubscription_Should_ThrowArgumentNullException_WhenSubscriptionIsNull()
    {
        // Arrange
        ScheduleWindow sut = ScheduleWindow.EnsureForDigestScheduling([Weekdays.Friday], [new TimeOnly(18, 0)]);

        // Act & Assert
        Assert.Throws<ArgumentNullException>(() => sut.ApplyToSubscription(null!));
    }
}

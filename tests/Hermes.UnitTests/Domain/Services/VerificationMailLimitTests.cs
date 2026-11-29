using Hermes.Domain.Services;
using Xunit;

namespace Hermes.UnitTests.Domain.Services;

/// <summary>
/// Contains unit tests for <see cref="VerificationMailLimit"/>, focusing on the exact boundaries of both limits.
/// </summary>
public sealed class VerificationMailLimitTests
{
    private static readonly DateTime _now = new(2026, 12, 1, 12, 0, 0, DateTimeKind.Utc);

    /// <summary>
    /// Tests that the first mail is allowed right away.
    /// </summary>
    [Fact]
    public void GetWaitTime_Should_ReturnNull_When_NoMailWasSent() =>
        Assert.Null(VerificationMailLimit.GetWaitTime([], _now));

    /// <summary>
    /// Tests that the next mail is allowed exactly when the cooldown is over, not earlier.
    /// </summary>
    [Theory]
    [InlineData(0, 60)]
    [InlineData(15, 45)]
    [InlineData(59, 1)]
    [InlineData(60, null)]
    [InlineData(61, null)]
    public void GetWaitTime_Should_ReturnRemainingCooldown(int secondsSinceLastMail, int? expectedSeconds)
    {
        // Act
        TimeSpan? waitTime = VerificationMailLimit.GetWaitTime([_now.AddSeconds(-secondsSinceLastMail)], _now);

        // Assert
        Assert.Equal(expectedSeconds, waitTime?.TotalSeconds);
    }

    /// <summary>
    /// Tests that only the latest mail counts for the cooldown, regardless of the order.
    /// </summary>
    [Fact]
    public void GetWaitTime_Should_UseLatestMail_When_MailsAreUnordered()
    {
        // Act
        TimeSpan? waitTime = VerificationMailLimit.GetWaitTime(
            [_now.AddMinutes(-5), _now.AddSeconds(-20), _now.AddHours(-3)],
            _now);

        // Assert
        Assert.Equal(TimeSpan.FromSeconds(40), waitTime);
    }

    /// <summary>
    /// Tests that the last mail below the maximum is still allowed, but not one more. The next one must wait until the oldest
    /// mail is older than the window.
    /// </summary>
    [Fact]
    public void GetWaitTime_Should_WaitForOldestMail_When_MaximumIsReached()
    {
        // Arrange: one mail per hour; the oldest one was sent 10 hours ago
        List<DateTime> maximum = [.. Enumerable.Range(1, VerificationMailLimit.MAX_MAILS_PER_WINDOW).Select(hours => _now.AddHours(-hours))];

        // Act & Assert
        Assert.Null(VerificationMailLimit.GetWaitTime(maximum[..^1], _now));
        Assert.Equal(TimeSpan.FromHours(14), VerificationMailLimit.GetWaitTime(maximum, _now));

        DateTime oldestLeavesWindow = maximum[^1] + VerificationMailLimit.Window;
        Assert.Equal(TimeSpan.FromTicks(1), VerificationMailLimit.GetWaitTime(maximum, oldestLeavesWindow.AddTicks(-1)));
        Assert.Null(VerificationMailLimit.GetWaitTime(maximum, oldestLeavesWindow));
    }

    /// <summary>
    /// Tests that the longer wait time counts if both limits apply: the oldest mail leaves the window in 10 seconds,
    /// but the cooldown takes another 55 seconds.
    /// </summary>
    [Fact]
    public void GetWaitTime_Should_ReturnCooldown_When_ItIsLongerThanTheWindow()
    {
        // Arrange
        List<DateTime> sentAt =
        [
            _now.AddSeconds(-5),
            .. Enumerable.Range(1, VerificationMailLimit.MAX_MAILS_PER_WINDOW - 2).Select(hours => _now.AddHours(-hours)),
            _now - VerificationMailLimit.Window + TimeSpan.FromSeconds(10)
        ];
        Assert.Equal(VerificationMailLimit.MAX_MAILS_PER_WINDOW, sentAt.Count);

        // Act & Assert
        Assert.Equal(TimeSpan.FromSeconds(55), VerificationMailLimit.GetWaitTime(sentAt, _now));
    }

    /// <summary>
    /// Tests that mails outside the window no longer count, no matter how many there are.
    /// </summary>
    [Fact]
    public void GetWaitTime_Should_IgnoreMailsOutsideWindow()
    {
        // Arrange
        IEnumerable<DateTime> sentAt = Enumerable.Repeat(_now - VerificationMailLimit.Window, 50);

        // Act & Assert
        Assert.Null(VerificationMailLimit.GetWaitTime(sentAt, _now));
    }
}

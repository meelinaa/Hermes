using Hermes.Domain.Entities;
using Hermes.Domain.Enums;
using Hermes.Domain.ValueObjects;
using Xunit;

namespace Hermes.UnitTests.Domain.Entities;

/// <summary>
/// Contains unit tests for the <see cref="NotificationLog"/> domain entity, focusing on delivery state transitions and retry rules.
/// </summary>
public sealed class NotificationLogTests
{
    private static NotificationLog CreatePending() =>
        NotificationLog.Create(new UserId(1), DeliveryChannel.Email, new DateTime(2026, 12, 1, 8, 0, 0, DateTimeKind.Utc), new NewsletterId(1), DateTime.UtcNow);

    /// <summary>
    /// Tests that a failed delivery can be reopened while attempts are left and that reopening does not count as another failure.
    /// </summary>
    [Fact]
    public void ReopenForRetry_Should_SetPendingWithoutIncrementingRetryCount_When_AttemptsRemain()
    {
        // Arrange
        NotificationLog sut = CreatePending();
        sut.MarkAsFailed("SMTP timeout", new DateTime(2026, 12, 1, 8, 5, 0, DateTimeKind.Utc));
        DateTime reopenedAt = new(2026, 12, 1, 8, 6, 0, DateTimeKind.Utc);

        // Act
        sut.ReopenForRetry(reopenedAt);

        // Assert
        Assert.Equal(NotificationStatus.Pending, sut.Status);
        Assert.Equal(1, sut.RetryCount);
        Assert.Equal(reopenedAt, sut.CreatedAtUtc);
        Assert.Null(sut.NextRetryAt);
    }

    /// <summary>
    /// Tests that the retry budget is exhausted after <see cref="NotificationLog.MAX_DELIVERY_ATTEMPTS"/> failures.
    /// </summary>
    [Fact]
    public void CanRetryDelivery_Should_BeFalse_When_MaxAttemptsFailed()
    {
        // Arrange
        NotificationLog sut = CreatePending();

        // Act
        for (int attempt = 0; attempt < NotificationLog.MAX_DELIVERY_ATTEMPTS; attempt++)
            sut.MarkAsFailed("SMTP timeout");

        // Assert
        Assert.False(sut.CanRetryDelivery);
        Assert.Throws<InvalidOperationException>(() => sut.ReopenForRetry(DateTime.UtcNow));
    }

    /// <summary>
    /// Tests that a sent newsletter has its real time, not the planned one, and no error of an earlier attempt.
    /// </summary>
    [Fact]
    public void MarkAsSent_Should_SetTimeAndClearError()
    {
        // Arrange
        DateTime sentAt = new(2026, 12, 1, 8, 6, 30, DateTimeKind.Utc);
        NotificationLog sut = CreatePending();
        sut.MarkAsFailed("SMTP timeout", sentAt);

        // Act
        sut.MarkAsSent(sentAt);

        // Assert
        Assert.Equal<(NotificationStatus, DateTime?, int)>((NotificationStatus.Sent, sentAt, 1), (sut.Status, sut.SentAt, sut.RetryCount));
        Assert.Equal<(string?, DateTime?)>((null, null), (sut.ErrorMessage, sut.NextRetryAt));
    }

    /// <summary>
    /// Tests that a worker that takes over an attempt has the full time for it, and that this attempt counts.
    /// </summary>
    [Fact]
    public void ReclaimLease_Should_RestartAndCountAttempt()
    {
        // Arrange
        DateTime reclaimedAt = new(2026, 12, 1, 8, 30, 0, DateTimeKind.Utc);
        NotificationLog sut = CreatePending();

        // Act
        sut.ReclaimLease(reclaimedAt);

        // Assert
        Assert.Equal((NotificationStatus.Pending, reclaimedAt, 1), (sut.Status, sut.CreatedAtUtc, sut.RetryCount));
    }

    /// <summary>
    /// Tests that a sent delivery is final and cannot be reopened.
    /// </summary>
    [Fact]
    public void ReopenForRetry_Should_Throw_When_DeliveryWasSent()
    {
        // Arrange
        NotificationLog sut = CreatePending();
        sut.MarkAsSent(new DateTime(2026, 12, 1, 8, 0, 30, DateTimeKind.Utc));

        // Act & Assert
        Assert.False(sut.CanRetryDelivery);
        Assert.Throws<InvalidOperationException>(() => sut.ReopenForRetry(DateTime.UtcNow));
    }
}

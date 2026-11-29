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
        NotificationLog.Create(new UserId(1), DeliveryChannel.Email, new DateTime(2026, 12, 1, 8, 0, 0, DateTimeKind.Utc), new NewsletterId(1));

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

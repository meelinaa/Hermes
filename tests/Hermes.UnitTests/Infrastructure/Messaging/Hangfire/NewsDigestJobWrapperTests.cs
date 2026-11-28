using Hangfire;
using Hangfire.Common;
using Hangfire.States;
using Hermes.Application.Services.NotificationLogs;
using Hermes.Domain.ValueObjects;
using Hermes.Infrastructure.Adapters.Outbound.Messaging.Hangfire;
using Moq;
using Xunit;

namespace Hermes.UnitTests.Infrastructure.Messaging.Hangfire;

/// <summary>
/// Contains unit tests for <see cref="NewsDigestJobWrapper"/>, verifying the Hangfire job shape used for digest delivery.
/// </summary>
public sealed class NewsDigestJobWrapperTests
{
    [Fact]
    public void EnqueueSendNewsDigest_Should_EnqueueNotificationJobServiceSendNewsDigest()
    {
        // Arrange
        Mock<IBackgroundJobClient> jobClient = new();
        jobClient.Setup(c => c.Create(It.IsAny<Job>(), It.IsAny<IState>())).Returns("job-1");
        NewsDigestJobWrapper sut = new(jobClient.Object);
        DateTime slotUtc = new(2026, 11, 28, 8, 0, 0, DateTimeKind.Utc);

        // Act
        string? jobId = sut.EnqueueSendNewsDigest(new UserId(7), new NewsletterId(42), slotUtc);

        // Assert
        Assert.Equal("job-1", jobId);
        jobClient.Verify(
            c => c.Create(
                It.Is<Job>(job =>
                    job.Type == typeof(NotificationJobService) &&
                    job.Method.Name == nameof(NotificationJobService.SendNewsDigestAsync) &&
                    Equals(job.Args[0], new UserId(7)) &&
                    Equals(job.Args[1], new NewsletterId(42)) &&
                    Equals(job.Args[2], slotUtc)),
                It.IsAny<EnqueuedState>()),
            Times.Once);
    }
}

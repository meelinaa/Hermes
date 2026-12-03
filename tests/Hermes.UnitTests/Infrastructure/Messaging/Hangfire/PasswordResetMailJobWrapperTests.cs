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
/// Queuing mails with a link for a new password (<see cref="PasswordResetMailJobWrapper"/>). The job only contains the id.
/// </summary>
public sealed class PasswordResetMailJobWrapperTests
{
    private readonly Mock<IBackgroundJobClient> _client = new();

    /// <summary>
    /// Without an account, the job gets the id 0 and does nothing (see <see cref="NotificationJobService.SendPasswordResetMailAsync"/>).
    /// </summary>
    [Theory]
    [InlineData(7, 7)]
    [InlineData(null, 0)]
    public void EnqueueSendPasswordResetMail_Should_QueueJobWithId(int? userId, int queuedId)
    {
        // Arrange
        Job? job = null;
        _client.Setup(client => client.Create(It.IsAny<Job>(), It.IsAny<EnqueuedState>()))
            .Callback((Job created, IState _) => job = created)
            .Returns("42");

        // Act
        string? id = new PasswordResetMailJobWrapper(_client.Object).EnqueueSendPasswordResetMail(userId is null ? null : new UserId(userId.Value));

        // Assert
        Assert.Equal("42", id);
        Assert.Equal(
            (typeof(NotificationJobService), nameof(NotificationJobService.SendPasswordResetMailAsync), new UserId(queuedId)),
            (job!.Type, job.Method.Name, (UserId)job.Args[0]));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void EnqueueSendPasswordResetMail_Should_Throw_When_UserIdIsInvalid(int userId)
    {
        Assert.Throws<ArgumentOutOfRangeException>(
            () => new PasswordResetMailJobWrapper(_client.Object).EnqueueSendPasswordResetMail(new UserId(userId)));
        _client.VerifyNoOtherCalls();
    }
}

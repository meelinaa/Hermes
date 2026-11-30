using Hangfire;
using Hangfire.Common;
using Hangfire.States;
using Hermes.Application.Services.NotificationLogs;
using Hermes.Domain.ValueObjects;
using Hermes.Infrastructure.Adapters.Outbound.Messaging.Hangfire;
using Moq;
using Xunit;

namespace Hermes.UnitTests.Infrastructure.Messaging.Hangfire;

public sealed class VerificationMailJobWrapperTests
{
    private readonly Mock<IBackgroundJobClient> _client = new();

    /// <summary>
    /// Tests that the worker sends the mail to the correct user.
    /// </summary>
    [Fact]
    public void EnqueueSendVerificationMail_Should_QueueMailForUser()
    {
        // Arrange
        Job? job = null;
        _client.Setup(client => client.Create(It.IsAny<Job>(), It.IsAny<EnqueuedState>()))
            .Callback((Job created, IState _) => job = created)
            .Returns("42");

        // Act
        string? id = new VerificationMailJobWrapper(_client.Object).EnqueueSendVerificationMail(new UserId(7));

        // Assert
        Assert.Equal("42", id);
        Assert.Equal(
            (typeof(NotificationJobService), nameof(NotificationJobService.SendVerificationMailAsync), new UserId(7)),
            (job!.Type, job.Method.Name, (UserId)job.Args[0]));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void EnqueueSendVerificationMail_Should_Throw_When_UserIdIsInvalid(int userId)
    {
        Assert.Throws<ArgumentOutOfRangeException>(
            () => new VerificationMailJobWrapper(_client.Object).EnqueueSendVerificationMail(new UserId(userId)));
        _client.VerifyNoOtherCalls();
    }
}

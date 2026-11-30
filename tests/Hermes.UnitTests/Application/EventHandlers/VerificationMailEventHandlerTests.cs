using Hermes.Application.EventHandlers;
using Hermes.Application.Ports.Outbound.Messaging;
using Hermes.Domain.Events;
using Hermes.Domain.ValueObjects;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using Xunit;

namespace Hermes.UnitTests.Application.EventHandlers;

/// <summary>
/// Tests that users get a verification code after registering and after changing their email address.
/// </summary>
public sealed class VerificationMailEventHandlerTests
{
    private static readonly UserId _userId = new(7);

    private readonly Mock<IVerificationMailJobService> _jobs = new();

    [Fact]
    public async Task HandleAsync_Should_SendCode_AfterRegistering()
    {
        await new UserRegisteredEventHandler(_jobs.Object, NullLogger<UserRegisteredEventHandler>.Instance)
            .HandleAsync(new UserRegisteredEvent(_userId));

        _jobs.Verify(jobs => jobs.EnqueueSendVerificationMail(_userId), Times.Once);
    }

    [Fact]
    public async Task HandleAsync_Should_SendCode_AfterChangingTheAddress()
    {
        await new UserEmailChangedEventHandler(_jobs.Object, NullLogger<UserEmailChangedEventHandler>.Instance)
            .HandleAsync(new UserEmailChangedEvent(_userId));

        _jobs.Verify(jobs => jobs.EnqueueSendVerificationMail(_userId), Times.Once);
    }
}

using Hermes.Application.Ports.Outbound.Messaging;
using Hermes.Application.Ports.Outbound.Persistence;
using Hermes.Application.Services.Outbox;
using Hermes.Domain.Entities;
using Hermes.Domain.Events;
using Hermes.Domain.ValueObjects;
using Hermes.Infrastructure.Adapters.Outbound.Persistence.Outbox;
using Hermes.UnitTests.TestHelpers;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Time.Testing;
using Moq;
using Xunit;

namespace Hermes.UnitTests.Infrastructure.Persistence.Outbox;

/// <summary>
/// Contains unit tests for <see cref="OutboxMessageProcessor"/> with the real <see cref="JsonDomainEventSerializer"/>.
/// <c>OutboxIntegrationTests</c> verify which messages are processed, because this depends on MySQL.
/// </summary>
public sealed class OutboxMessageProcessorTests
{
    private readonly List<OutboxMessage> _messages = [];
    private readonly Mock<IOutboxStore> _store = new();
    private readonly Mock<IDomainEventDispatcher> _dispatcher = new();
    private readonly CapturingLogger<OutboxMessageProcessor> _logger = new();
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 11, 30, 12, 0, 0, TimeSpan.Zero));

    public OutboxMessageProcessorTests()
    {
        _store
            .Setup(store => store.ProcessPendingAsync(
                It.IsAny<int>(), It.IsAny<int>(), It.IsAny<DateTime>(), It.IsAny<Func<OutboxMessage, Task>>(), It.IsAny<CancellationToken>()))
            .Returns(async (int _, int _, DateTime _, Func<OutboxMessage, Task> processAsync, CancellationToken _) =>
            {
                foreach (OutboxMessage message in _messages)
                    await processAsync(message);
            });
    }

    private OutboxMessageProcessor CreateSut() =>
        new(_store.Object, new JsonDomainEventSerializer(), _dispatcher.Object, _time, _logger);

    private OutboxMessage AddMessage(string type = nameof(UserRegisteredEvent), string content = """{"UserId":{"Value":42}}""")
    {
        OutboxMessage message = OutboxMessage.Create(type, content, _time.GetUtcNow().UtcDateTime);
        _messages.Add(message);
        return message;
    }

    /// <summary>
    /// Tests that events are handled and then marked as processed. Older versions stored the full name of the event and
    /// addresses, so these messages must still work after an update.
    /// </summary>
    [Theory]
    [InlineData("UserRegisteredEvent", """{"UserId":{"Value":42}}""")]
    [InlineData("Hermes.Domain.Events.UserRegisteredEvent", """{"UserId":{"Value":42}}""")]
    [InlineData(
        "Hermes.Domain.Events.UserRegisteredEvent, Hermes.Domain, Version=1.0.0.0, Culture=neutral, PublicKeyToken=null",
        """{"UserId":{"Value":42},"Email":"old@example.org"}""")]
    public async Task Message_Should_BeMarkedAsProcessed_When_EventIsHandled(string type, string content)
    {
        // Arrange
        OutboxMessage message = AddMessage(type, content);

        // Act
        int processed = await CreateSut().ProcessPendingMessagesAsync();

        // Assert
        Assert.Equal(1, processed);
        Assert.Equal((_time.GetUtcNow().UtcDateTime, null, 0), (message.ProcessedAtUtc, message.Error, message.RetryCount));
        _dispatcher.Verify(dispatcher => dispatcher.DispatchAsync(new UserRegisteredEvent(new UserId(42)), It.IsAny<CancellationToken>()), Times.Once);
    }

    /// <summary>
    /// Tests that messages that cannot be handled keep the reason, which is also logged. Others are still processed.
    /// </summary>
    [Theory]
    [InlineData("UnknownEvent", "{}", "The event 'UnknownEvent' is unknown.")]
    [InlineData("UserRegisteredEvent", "null", "The event 'UserRegisteredEvent' has no content.")]
    [InlineData("UserRegisteredEvent", "{", "JSON")]
    [InlineData("UserEmailChangedEvent", """{"UserId":{"Value":1}}""", "The queue is not available.")]
    public async Task Message_Should_BeMarkedAsFailed_When_ItCannotBeHandled(string type, string content, string expectedError)
    {
        // Arrange
        _dispatcher
            .Setup(dispatcher => dispatcher.DispatchAsync(It.IsAny<UserEmailChangedEvent>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new InvalidOperationException("The queue is not available."));
        OutboxMessage failing = AddMessage(type, content);
        OutboxMessage other = AddMessage();

        // Act
        int processed = await CreateSut().ProcessPendingMessagesAsync();

        // Assert
        Assert.Equal(1, processed);
        Assert.Equal((null, 1), (failing.ProcessedAtUtc, failing.RetryCount));
        Assert.Contains(expectedError, failing.Error);
        Assert.NotNull(other.ProcessedAtUtc);
        Assert.Equal(LogLevel.Error, Assert.Single(_logger.Entries).Level);
    }

    /// <summary>
    /// Tests that a message stays pending if the worker stops while it is being handled. This must not count as a failure.
    /// </summary>
    [Fact]
    public async Task Message_Should_StayPending_When_WorkerStops()
    {
        // Arrange
        using CancellationTokenSource workerStops = new();
        _dispatcher
            .Setup(dispatcher => dispatcher.DispatchAsync(It.IsAny<IDomainEvent>(), workerStops.Token))
            .Callback(workerStops.Cancel)
            .ThrowsAsync(new OperationCanceledException(workerStops.Token));
        OutboxMessage message = AddMessage();

        // Act
        int processed = await CreateSut().ProcessPendingMessagesAsync(cancellationToken: workerStops.Token);

        // Assert
        Assert.Equal(0, processed);
        Assert.Equal((null, null, 0), (message.ProcessedAtUtc, message.Error, message.RetryCount));
    }

    /// <summary>
    /// Tests which messages are processed: at most the given number, only after the API had enough time to handle them
    /// itself, and at most five times. Finished messages are deleted after a week.
    /// </summary>
    [Fact]
    public async Task Store_Should_GetLimits()
    {
        DateTime now = _time.GetUtcNow().UtcDateTime;

        await CreateSut().ProcessPendingMessagesAsync(50);
        await CreateSut().DeleteFinishedMessagesAsync();

        _store.Verify(store => store.ProcessPendingAsync(
            50, 5, now.AddSeconds(-30), It.IsAny<Func<OutboxMessage, Task>>(), It.IsAny<CancellationToken>()), Times.Once);
        _store.Verify(store => store.DeleteFinishedAsync(now.AddDays(-7), 5, It.IsAny<CancellationToken>()), Times.Once);
    }
}

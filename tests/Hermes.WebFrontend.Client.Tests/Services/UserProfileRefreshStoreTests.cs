namespace Hermes.WebFrontend.Client.Tests.Services;

/// <summary>
/// Tests the notifications about a changed profile (<see cref="UserProfileRefreshStore"/>).
/// </summary>
public sealed class UserProfileRefreshStoreTests
{
    /// <summary>
    /// Tests that a page that cannot reload does not stop the others, and that its error is logged instead of lost.
    /// </summary>
    [Fact]
    public async Task NotifyAsync_Should_CallOtherListeners_AndLogFailure()
    {
        // Arrange
        Mock<ILogger<UserProfileRefreshStore>> logger = new();
        UserProfileRefreshStore sut = new(logger.Object);
        int calls = 0;
        sut.Subscribe(() => throw new InvalidOperationException("The page is broken."));
        sut.Subscribe(() =>
        {
            calls++;
            return Task.CompletedTask;
        });

        // Act
        await sut.NotifyAsync();

        // Assert
        Assert.Equal(1, calls);
        logger.Verify(
            log => log.Log(
                LogLevel.Warning,
                It.IsAny<EventId>(),
                It.IsAny<It.IsAnyType>(),
                It.IsAny<InvalidOperationException>(),
                It.IsAny<Func<It.IsAnyType, Exception?, string>>()),
            Times.Once);
    }

    /// <summary>
    /// Tests that a listener is only called once, even if it registers twice, and not after it unsubscribed.
    /// </summary>
    [Fact]
    public async Task Subscribe_Should_IgnoreDuplicates_AndUnsubscribe_Should_StopCalls()
    {
        // Arrange
        UserProfileRefreshStore sut = new(NullLogger<UserProfileRefreshStore>.Instance);
        int calls = 0;
        Func<Task> listener = () =>
        {
            calls++;
            return Task.CompletedTask;
        };
        sut.Subscribe(listener);
        sut.Subscribe(listener);

        // Act
        await sut.NotifyAsync();
        sut.Unsubscribe(listener);
        await sut.NotifyAsync();

        // Assert
        Assert.Equal(1, calls);
    }
}

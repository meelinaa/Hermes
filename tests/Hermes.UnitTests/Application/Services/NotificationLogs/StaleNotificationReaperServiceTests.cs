using Hermes.Application.Services.NotificationLogs;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using Xunit;
using Hermes.Application.Ports.Outbound.Persistence;

namespace Hermes.UnitTests.Application.Services.NotificationLogs;

/// <summary>
/// Contains unit tests for <see cref="StaleNotificationReaperService"/>.
/// </summary>
public sealed class StaleNotificationReaperServiceTests
{
    [Fact]
    public async Task RunAsync_Should_ReapWithConfiguredThreshold_AndReturnCount()
    {
        // Arrange
        using CancellationTokenSource cts = new();
        Mock<INotificationLogRepository> repository = new();
        repository.Setup(r => r.ReapStalePendingNotificationsAsync(StaleNotificationReaperService.StaleThreshold, cts.Token))
            .ReturnsAsync(3);

        StaleNotificationReaperService sut = new(repository.Object, NullLogger<StaleNotificationReaperService>.Instance);

        // Act
        int reaped = await sut.RunAsync(cts.Token);

        // Assert
        Assert.Equal(3, reaped);
        repository.Verify(r => r.ReapStalePendingNotificationsAsync(StaleNotificationReaperService.StaleThreshold, cts.Token), Times.Once);
    }

    [Fact]
    public async Task RunAsync_Should_ReturnZero_WhenNothingIsStale()
    {
        // Arrange
        Mock<INotificationLogRepository> repository = new();
        repository.Setup(r => r.ReapStalePendingNotificationsAsync(It.IsAny<TimeSpan>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(0);

        StaleNotificationReaperService sut = new(repository.Object, NullLogger<StaleNotificationReaperService>.Instance);

        // Act
        int reaped = await sut.RunAsync();

        // Assert
        Assert.Equal(0, reaped);
    }
}

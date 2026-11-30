using Hermes.Application.Ports.Outbound.Persistence;
using Hermes.Application.Services.Maintenance;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using Moq;
using Xunit;

namespace Hermes.UnitTests.Application.Services.Maintenance;

public sealed class OldDataCleanupServiceTests
{
    /// <summary>
    /// Tests that tokens are deleted as soon as their session has ended, and the log of deliveries after 90 days.
    /// </summary>
    [Fact]
    public async Task RunAsync_Should_UseCorrectTimes()
    {
        // Arrange
        FakeTimeProvider time = new(new DateTimeOffset(2026, 12, 1, 3, 0, 0, TimeSpan.Zero));
        Mock<IRefreshTokenRepository> tokens = new(MockBehavior.Strict);
        tokens.Setup(store => store.DeleteEndedSessionsAsync(new DateTime(2026, 12, 1, 3, 0, 0), It.IsAny<CancellationToken>())).ReturnsAsync(1);
        Mock<INotificationLogRepository> logs = new(MockBehavior.Strict);
        logs.Setup(store => store.DeleteUpToAsync(new DateTime(2026, 9, 2, 3, 0, 0), It.IsAny<CancellationToken>())).ReturnsAsync(2);

        // Act
        await new OldDataCleanupService(tokens.Object, logs.Object, time, NullLogger<OldDataCleanupService>.Instance).RunAsync();

        // Assert
        tokens.VerifyAll();
        logs.VerifyAll();
    }
}

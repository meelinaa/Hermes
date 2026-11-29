using Hermes.Application.Ports.Outbound.Persistence;
using Hermes.Application.Services.Users;
using Hermes.Domain.Services;
using Microsoft.Extensions.Time.Testing;
using Moq;
using Xunit;

namespace Hermes.UnitTests.Application.Services.Users;

/// <summary>
/// Contains unit tests for <see cref="VerificationMailCleanupService"/>.
/// </summary>
public sealed class VerificationMailCleanupServiceTests
{
    /// <summary>
    /// Tests that exactly those records are deleted that no longer count towards the limit. Deleting earlier would weaken it.
    /// </summary>
    [Fact]
    public async Task RunAsync_Should_DeleteRecordsThatNoLongerCount()
    {
        // Arrange
        using CancellationTokenSource cts = new();
        DateTimeOffset now = new(2026, 12, 1, 12, 0, 0, TimeSpan.Zero);
        DateTime expectedCutoff = now.UtcDateTime - VerificationMailLimit.Window;
        Mock<IUserVerificationStore> store = new();
        store.Setup(s => s.DeleteVerificationMailsUpToAsync(expectedCutoff, cts.Token)).ReturnsAsync(4);
        VerificationMailCleanupService sut = new(store.Object, new FakeTimeProvider(now));

        // Act
        int deleted = await sut.RunAsync(cts.Token);

        // Assert
        Assert.Equal(4, deleted);
        Assert.Null(VerificationMailLimit.GetWaitTime(
            Enumerable.Repeat(expectedCutoff, VerificationMailLimit.MAX_MAILS_PER_WINDOW), now.UtcDateTime));
    }
}

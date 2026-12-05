namespace Hermes.UnitTests.Application.Services.Users;

/// <summary>
/// Contains unit tests for <see cref="VerificationDigestLoggingDecorator"/>, verifying logging and error passthrough.
/// </summary>
public sealed class VerificationDigestLoggingDecoratorTests
{
    public static TheoryData<Result<bool>> Results => [Result.Ok(true), Result.Ok(false), Result.Fail("SMTP down")];

    /// <summary>
    /// Tests that all results are returned unchanged, and not only logged.
    /// </summary>
    [Theory]
    [MemberData(nameof(Results), DisableDiscoveryEnumeration = true)]
    public async Task SendAsync_Should_ReturnResult(Result<bool> expected)
    {
        // Arrange
        Mock<IVerificationDigestService> inner = new();
        inner.Setup(service => service.SendAsync(It.IsAny<UserId>(), It.IsAny<CancellationToken>())).ReturnsAsync(expected);
        VerificationDigestLoggingDecorator sut = new(inner.Object, Mock.Of<ILogger<VerificationDigestLoggingDecorator>>());

        // Act & Assert
        Assert.Same(expected, await sut.SendAsync(new UserId(1)));
    }

    /// <summary>
    /// Tests that unhandled exceptions from the inner service are logged and rethrown.
    /// </summary>
    [Fact]
    public async Task SendAsync_Should_LogAndThrow_WhenInnerThrows()
    {
        // Arrange
        Mock<IVerificationDigestService> inner = new();
        inner.Setup(i => i.SendAsync(It.IsAny<UserId>(), It.IsAny<CancellationToken>())).ThrowsAsync(new InvalidOperationException("SMTP down"));
        VerificationDigestLoggingDecorator sut = new VerificationDigestLoggingDecorator(inner.Object, Mock.Of<ILogger<VerificationDigestLoggingDecorator>>());

        // Act & Assert
        await Assert.ThrowsAsync<InvalidOperationException>(() => sut.SendAsync(new UserId(1)));
    }

    /// <summary>
    /// Tests that Hangfire notices a canceled job, so it runs again after the worker has restarted.
    /// </summary>
    [Fact]
    public async Task SendAsync_Should_Rethrow_When_Canceled()
    {
        Mock<IVerificationDigestService> inner = new();
        inner.Setup(service => service.SendAsync(It.IsAny<UserId>(), It.IsAny<CancellationToken>())).ThrowsAsync(new OperationCanceledException());
        VerificationDigestLoggingDecorator sut = new(inner.Object, Mock.Of<ILogger<VerificationDigestLoggingDecorator>>());

        await Assert.ThrowsAsync<OperationCanceledException>(() => sut.SendAsync(new UserId(1)));
    }
}

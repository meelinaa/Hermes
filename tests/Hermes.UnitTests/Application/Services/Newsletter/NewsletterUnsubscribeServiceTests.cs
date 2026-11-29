using FluentResults;
using Hermes.Application.Errors;
using Hermes.Application.Ports.Outbound.Persistence;
using Hermes.Application.Ports.Outbound.Security;
using Hermes.Application.Services.Newsletter;
using Hermes.Domain.ValueObjects;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using Xunit;

namespace Hermes.UnitTests.Application.Services.Newsletter;

/// <summary>
/// Contains unit tests for <see cref="NewsletterUnsubscribeService"/>, the use case behind the unsubscribe link (M15).
/// </summary>
public sealed class NewsletterUnsubscribeServiceTests
{
    private const string VALID_TOKEN = "valid-token";

    private readonly Mock<IUnsubscribeTokenProvider> _tokens = new();
    private readonly Mock<INewsletterSubscriptionStore> _newsletters = new();

    public NewsletterUnsubscribeServiceTests()
    {
        UserId userId = new(5);
        NewsletterId newsletterId = new(50);
        _tokens.Setup(provider => provider.TryReadToken(VALID_TOKEN, out userId, out newsletterId)).Returns(true);
    }

    private NewsletterUnsubscribeService CreateSut() =>
        new(_tokens.Object, _newsletters.Object, NullLogger<NewsletterUnsubscribeService>.Instance);

    /// <summary>
    /// Tests that checking a link never changes anything, because mail scanners open links automatically.
    /// </summary>
    [Fact]
    public void CheckToken_Should_ReturnNewsletterWithoutChangingAnything_When_TokenIsValid()
    {
        // Act
        Result<NewsletterId> result = CreateSut().CheckToken(VALID_TOKEN);

        // Assert
        Assert.True(result.IsSuccess);
        Assert.Equal(new NewsletterId(50), result.Value);
        _newsletters.VerifyNoOtherCalls();
    }

    /// <summary>
    /// Tests that an invalid token is rejected before any database access.
    /// </summary>
    [Theory]
    [InlineData(null)]
    [InlineData("forged")]
    public async Task CheckToken_And_UnsubscribeAsync_Should_FailWithoutDatabaseAccess_When_TokenIsInvalid(string? token)
    {
        // Arrange
        NewsletterUnsubscribeService sut = CreateSut();

        // Act
        Result<NewsletterId> checkResult = sut.CheckToken(token);
        Result<NewsletterId> unsubscribeResult = await sut.UnsubscribeAsync(token);

        // Assert
        Assert.IsType<InvalidUnsubscribeTokenError>(checkResult.Errors.Single());
        Assert.IsType<InvalidUnsubscribeTokenError>(unsubscribeResult.Errors.Single());
        _newsletters.VerifyNoOtherCalls();
    }

    /// <summary>
    /// Tests that exactly the subscription from the token is paused, and that unsubscribing also succeeds
    /// if it was already paused or deleted (<paramref name="wasActive"/> is false).
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task UnsubscribeAsync_Should_PauseSubscriptionFromToken(bool wasActive)
    {
        // Arrange
        _newsletters.Setup(store => store.TryDisableNewsAsync(new UserId(5), new NewsletterId(50), It.IsAny<CancellationToken>()))
            .ReturnsAsync(wasActive);

        // Act
        Result<NewsletterId> result = await CreateSut().UnsubscribeAsync(VALID_TOKEN);

        // Assert
        Assert.True(result.IsSuccess);
        Assert.Equal(new NewsletterId(50), result.Value);
        _newsletters.Verify(
            store => store.TryDisableNewsAsync(new UserId(5), new NewsletterId(50), It.IsAny<CancellationToken>()),
            Times.Once);
        _newsletters.VerifyNoOtherCalls();
    }
}

using System.Buffers.Text;
using Hermes.Application.Options.Newsletter;
using Hermes.Domain.ValueObjects;
using Hermes.Infrastructure.Adapters.Outbound.Security;
using Microsoft.Extensions.Options;
using Xunit;

namespace Hermes.UnitTests.Infrastructure.Security;

/// <summary>
/// Contains unit tests for <see cref="HmacUnsubscribeTokenProvider"/>: only unmodified tokens signed with the same key are accepted.
/// </summary>
public sealed class HmacUnsubscribeTokenProviderTests
{
    private const string SIGNING_KEY = "unit-test-unsubscribe-signing-key-32-chars";

    private static HmacUnsubscribeTokenProvider CreateSut(string signingKey = SIGNING_KEY) =>
        new(Options.Create(new UnsubscribeOptions { SigningKey = signingKey }));

    /// <summary>
    /// Tests that a token returns exactly the IDs it was created for.
    /// </summary>
    [Theory]
    [InlineData(1, 1)]
    [InlineData(42, 4711)]
    [InlineData(int.MaxValue, int.MaxValue)]
    public void TryReadToken_Should_ReturnIds_When_TokenIsValid(int userId, int newsletterId)
    {
        // Arrange
        HmacUnsubscribeTokenProvider sut = CreateSut();
        string token = sut.CreateToken(new UserId(userId), new NewsletterId(newsletterId));

        // Act
        bool isValid = sut.TryReadToken(token, out UserId readUserId, out NewsletterId readNewsletterId);

        // Assert
        Assert.True(isValid);
        Assert.Equal(userId, readUserId.Value);
        Assert.Equal(newsletterId, readNewsletterId.Value);
    }

    /// <summary>
    /// Tests that a token can be used in a URL without escaping.
    /// </summary>
    [Fact]
    public void CreateToken_Should_ReturnUrlSafeToken()
    {
        // Arrange
        HmacUnsubscribeTokenProvider sut = CreateSut();

        // Act
        string[] tokens = Enumerable.Range(1, 200).Select(id => sut.CreateToken(new UserId(id), new NewsletterId(id))).ToArray();

        // Assert
        Assert.All(tokens, token => Assert.Matches("^[A-Za-z0-9_-]{55}$", token));
        Assert.Equal(tokens.Length, tokens.Distinct().Count());
    }

    /// <summary>
    /// Tests that changing any single byte (version, IDs, or signature) invalidates the token.
    /// Otherwise one recipient could unsubscribe others by changing the IDs.
    /// </summary>
    [Fact]
    public void TryReadToken_Should_Reject_When_AnyByteWasChanged()
    {
        // Arrange
        HmacUnsubscribeTokenProvider sut = CreateSut();
        byte[] original = Base64Url.DecodeFromChars(sut.CreateToken(new UserId(7), new NewsletterId(9)));

        for (int i = 0; i < original.Length; i++)
        {
            byte[] changed = [.. original];
            changed[i] ^= 0x01;

            // Act
            bool isValid = sut.TryReadToken(Base64Url.EncodeToString(changed), out UserId userId, out NewsletterId newsletterId);

            // Assert
            Assert.False(isValid, $"Changed byte {i} was accepted.");
            Assert.Equal(default, userId);
            Assert.Equal(default, newsletterId);
        }
    }

    /// <summary>
    /// Tests that a token signed with another key is rejected.
    /// </summary>
    [Fact]
    public void TryReadToken_Should_Reject_When_SignedWithAnotherKey()
    {
        // Arrange
        string foreignToken = CreateSut("another-unsubscribe-signing-key-32-chars!!").CreateToken(new UserId(1), new NewsletterId(1));

        // Act & Assert
        Assert.False(CreateSut().TryReadToken(foreignToken, out _, out _));
    }

    /// <summary>
    /// Tests that unusable input is rejected without throwing, because the token comes from a public URL.
    /// </summary>
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("abc")]
    [InlineData("AQAAAAEAAAAB")]
    [InlineData("!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!")]
    [InlineData("ÄÖÜäöüß€ÄÖÜäöüß€ÄÖÜäöüß€ÄÖÜäöüß€ÄÖÜäöüß€ÄÖÜäöüß€ÄÖÜäöüß")]
    [InlineData("                                                       ")]
    public void TryReadToken_Should_RejectWithoutThrowing_When_InputIsUnusable(string? token)
    {
        Assert.False(CreateSut().TryReadToken(token, out _, out _));
    }

    /// <summary>
    /// Tests that a shortened or extended token is rejected, e.g. after a link was cut off.
    /// </summary>
    [Fact]
    public void TryReadToken_Should_Reject_When_LengthIsWrong()
    {
        // Arrange
        HmacUnsubscribeTokenProvider sut = CreateSut();
        string token = sut.CreateToken(new UserId(1), new NewsletterId(1));

        // Act & Assert
        Assert.False(sut.TryReadToken(token[..^1], out _, out _));
        Assert.False(sut.TryReadToken(token + "A", out _, out _));
        Assert.False(sut.TryReadToken(token + new string('A', 100_000), out _, out _));
    }

    /// <summary>
    /// Tests that no token is created for IDs that cannot exist.
    /// </summary>
    [Theory]
    [InlineData(0, 1)]
    [InlineData(1, 0)]
    [InlineData(-1, 1)]
    public void CreateToken_Should_Throw_When_IdIsNotPositive(int userId, int newsletterId)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => CreateSut().CreateToken(new UserId(userId), new NewsletterId(newsletterId)));
    }
}

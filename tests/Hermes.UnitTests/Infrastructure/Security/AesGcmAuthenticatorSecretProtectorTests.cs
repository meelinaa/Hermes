using Hermes.Application.Options.Newsletter;
using Hermes.Domain.ValueObjects;
using Hermes.Infrastructure.Adapters.Outbound.Security;
using Microsoft.Extensions.Options;
using Xunit;

namespace Hermes.UnitTests.Infrastructure.Security;

/// <summary>
/// Encryption of the secrets of authenticator apps (<see cref="AesGcmAuthenticatorSecretProtector"/>).
/// </summary>
public sealed class AesGcmAuthenticatorSecretProtectorTests
{
    private const string SIGNING_KEY = "unit-test-unsubscribe-signing-key-32-chars";
    private static readonly byte[] Secret = [.. Enumerable.Range(1, 20).Select(value => (byte)value)];

    private static AesGcmAuthenticatorSecretProtector Create(string key = SIGNING_KEY) =>
        new(Options.Create(new UnsubscribeOptions { SigningKey = key }));

    /// <summary>
    /// The secret can be decrypted again. The text does not contain it, and each encryption looks different.
    /// </summary>
    [Fact]
    public void Protect_Should_BeReversible_AndDifferentEachTime()
    {
        AesGcmAuthenticatorSecretProtector protector = Create();

        string first = protector.Protect(new UserId(3), Secret);
        string second = protector.Protect(new UserId(3), Secret);

        Assert.True(protector.TryUnprotect(new UserId(3), first, out byte[] secret));
        Assert.Equal(Secret, secret);
        Assert.NotEqual(first, second);
        Assert.DoesNotContain(Convert.ToBase64String(Secret), first);
        Assert.True(first.Length <= 128, "The column has 128 characters.");
    }

    /// <summary>
    /// A secret does not work in another account, with another key, or after a change of the text.
    /// </summary>
    [Fact]
    public void TryUnprotect_Should_Fail_ForOtherUsersKeysOrChanges()
    {
        string text = Create().Protect(new UserId(3), Secret);
        byte[] data = Convert.FromBase64String(text);
        data[^1] ^= 1;

        Assert.False(Create().TryUnprotect(new UserId(4), text, out byte[] secret));
        Assert.Empty(secret);
        Assert.False(Create("another-unsubscribe-signing-key-of-32-chars").TryUnprotect(new UserId(3), text, out _));
        Assert.False(Create().TryUnprotect(new UserId(3), Convert.ToBase64String(data), out _));
    }

    [Theory]
    [InlineData("")]
    [InlineData("not base64!")]
    [InlineData("AQID")]
    public void TryUnprotect_Should_Fail_ForInvalidTexts(string text) =>
        Assert.False(Create().TryUnprotect(new UserId(3), text, out _));

    /// <summary>
    /// Texts of a later format are not read as this one.
    /// </summary>
    [Fact]
    public void TryUnprotect_Should_Fail_ForOtherFormats()
    {
        byte[] data = Convert.FromBase64String(Create().Protect(new UserId(3), Secret));
        data[0] = 2;

        Assert.False(Create().TryUnprotect(new UserId(3), Convert.ToBase64String(data), out _));
    }
}

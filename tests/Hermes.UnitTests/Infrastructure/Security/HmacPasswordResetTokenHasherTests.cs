using Hermes.Application.Options.Newsletter;
using Hermes.Domain.ValueObjects;
using Hermes.Infrastructure.Adapters.Outbound.Security;
using Microsoft.Extensions.Options;
using Xunit;

namespace Hermes.UnitTests.Infrastructure.Security;

/// <summary>
/// Hashes of the secrets in links for a new password (<see cref="HmacPasswordResetTokenHasher"/>).
/// </summary>
public sealed class HmacPasswordResetTokenHasherTests
{
    private const string SIGNING_KEY = "unit-test-unsubscribe-signing-key-32-chars";
    private const string TOKEN = "AbCdEfGhIjKlMnOpQrStUvWxYz0123456789-_abcde";

    private static IOptions<UnsubscribeOptions> Key(string key = SIGNING_KEY) => Options.Create(new UnsubscribeOptions { SigningKey = key });

    private static string Hash(int userId = 1, string token = TOKEN, string signingKey = SIGNING_KEY) =>
        new HmacPasswordResetTokenHasher(Key(signingKey)).Hash(new UserId(userId), token);

    [Fact]
    public void Hash_Should_BeTheSame_ForTheSameUserTokenAndKey()
    {
        string hash = Hash();

        Assert.Matches("^[0-9A-F]{64}$", hash);
        Assert.Equal(hash, Hash());
    }

    [Theory]
    [InlineData(2, TOKEN, SIGNING_KEY)]
    [InlineData(1, TOKEN + "x", SIGNING_KEY)]
    [InlineData(1, TOKEN, SIGNING_KEY + "2")]
    public void Hash_Should_BeDifferent_ForAnotherUserTokenOrKey(int userId, string token, string signingKey) =>
        Assert.NotEqual(Hash(), Hash(userId, token, signingKey));

    /// <summary>
    /// A key of its own: the hash of a secret must never equal the hash of a verification code with the same text.
    /// </summary>
    [Fact]
    public void Hash_Should_DifferFromVerificationCodes() =>
        Assert.NotEqual(new HmacVerificationCodeHasher(Key()).Hash(new UserId(1), TOKEN), Hash());
}

using System.Security.Cryptography;
using System.Text;
using Hermes.Application.Options.Newsletter;
using Hermes.Domain.ValueObjects;
using Hermes.Infrastructure.Adapters.Outbound.Security;
using Microsoft.Extensions.Options;
using Xunit;

namespace Hermes.UnitTests.Infrastructure.Security;

/// <summary>
/// Tests that nobody can find out a code from its hash without the key (L21).
/// </summary>
public sealed class HmacVerificationCodeHasherTests
{
    private const string SIGNING_KEY = "unit-test-unsubscribe-signing-key-32-chars";

    private static string Hash(int userId = 1, string code = "123456", string signingKey = SIGNING_KEY) =>
        new HmacVerificationCodeHasher(Options.Create(new UnsubscribeOptions { SigningKey = signingKey })).Hash(new UserId(userId), code);

    /// <summary>
    /// Tests that the worker and the API create the same hash. The column in the database has space for 64 characters.
    /// </summary>
    [Fact]
    public void Hash_Should_BeTheSame_ForTheSameUserCodeAndKey()
    {
        string hash = Hash();

        Assert.Matches("^[0-9A-F]{64}$", hash);
        Assert.Equal(hash, Hash());
    }

    [Theory]
    [InlineData(2, "123456", SIGNING_KEY)]
    [InlineData(1, "123457", SIGNING_KEY)]
    [InlineData(1, "123456", SIGNING_KEY + "2")]
    public void Hash_Should_BeDifferent_ForAnotherUserCodeOrKey(int userId, string code, string signingKey) =>
        Assert.NotEqual(Hash(), Hash(userId, code, signingKey));

    /// <summary>
    /// Tests that users and codes are separated. Otherwise, the hash would be the same if a digit moves from one to the other.
    /// </summary>
    [Fact]
    public void Hash_Should_SeparateUserAndCode() =>
        Assert.NotEqual(Hash(userId: 1, code: "123456"), Hash(userId: 11, code: "23456"));

    /// <summary>
    /// Tests that the hash needs a key, but not the one that signs unsubscribe links. So none of them can be used as the other.
    /// </summary>
    [Fact]
    public void Hash_Should_UseItsOwnKey()
    {
        byte[] content = "1:123456"u8.ToArray();

        Assert.NotEqual(Convert.ToHexString(SHA256.HashData(content)), Hash());
        Assert.NotEqual(Convert.ToHexString(HMACSHA256.HashData(Encoding.UTF8.GetBytes(SIGNING_KEY), content)), Hash());
    }
}

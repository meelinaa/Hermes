using System.Diagnostics;
using Hermes.Application.Ports.Outbound.Security;
using Hermes.Infrastructure;
using Hermes.Infrastructure.Adapters.Outbound.Security;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Hermes.UnitTests.Infrastructure.Security;

public sealed class BCryptPasswordHasherTests
{
    private readonly BCryptPasswordHasher _hasher = new(workFactor: 8);

    /// <summary>
    /// Tests that Hermes uses the work factor 12, and that each hash has its own salt.
    /// </summary>
    [Fact]
    public void HashPassword_Should_UseWorkFactor12()
    {
        // Arrange
        using ServiceProvider services = new ServiceCollection().AddHermesSecurityAdapters().BuildServiceProvider();
        IPasswordHasher hasher = services.GetRequiredService<IPasswordHasher>();

        // Act
        string hash = hasher.HashPassword("secret");

        // Assert
        Assert.StartsWith("$2a$12$", hash);
        Assert.NotEqual(hash, hasher.HashPassword("secret"));
        Assert.True(hasher.VerifyPassword("secret", hash));
    }

    [Theory]
    [InlineData("Passwort 1ß", true)]
    [InlineData("Passwort 1", false)]
    [InlineData("passwort 1ß", false)]
    [InlineData("Passwort 1ß ", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void VerifyPassword_Should_OnlyAcceptSamePassword(string? password, bool expected) =>
        Assert.Equal(expected, _hasher.VerifyPassword(password!, _hasher.HashPassword("Passwort 1ß")));

    [Theory]
    [InlineData("")]
    [InlineData(null)]
    public void VerifyPassword_Should_RejectMissingHash(string? hash) => Assert.False(_hasher.VerifyPassword("secret", hash!));

    /// <summary>
    /// Tests that older hashes still work but should be replaced. This also covers hashes of earlier versions of BCrypt.
    /// </summary>
    [Theory]
    [InlineData("$2a$04$", 4, true)]
    [InlineData("$2b$07$", 7, true)]
    [InlineData("$2y$08$", 8, false)]
    [InlineData("$2a$09$", 9, false)]
    public void NeedsRehash_Should_BeTrue_ForLowerWorkFactors(string start, int workFactor, bool expected)
    {
        // Arrange
        string hash = start + new BCryptPasswordHasher(workFactor).HashPassword("secret")[start.Length..];

        // Act & Assert
        Assert.True(_hasher.VerifyPassword("secret", hash));
        Assert.Equal(expected, _hasher.NeedsRehash(hash));
    }

    /// <summary>
    /// Tests that rejecting a password takes as long as hashing it, even for an older hash, which could be checked much
    /// faster. Otherwise, the time would reveal which addresses have an older account. The fastest of many attempts counts,
    /// because others may have been interrupted.
    /// </summary>
    [Theory]
    [InlineData(4)]
    [InlineData(7)]
    [InlineData(8)]
    public void VerifyPassword_Should_TakeAsLongAsHashing_When_PasswordIsWrong(int workFactor)
    {
        // Arrange
        string hash = new BCryptPasswordHasher(workFactor).HashPassword("secret");
        List<TimeSpan> hashing = [];
        List<TimeSpan> rejecting = [];

        // Act
        for (int attempt = 0; attempt < 20; attempt++)
        {
            hashing.Add(Measure(() => _hasher.HashPassword("wrong")));
            rejecting.Add(Measure(() => _hasher.VerifyPassword("wrong", hash)));
        }

        // Assert
        Assert.InRange(rejecting.Min() / hashing.Min(), 0.7, 1.5);
    }

    private static TimeSpan Measure(Action action)
    {
        long start = Stopwatch.GetTimestamp();
        action();
        return Stopwatch.GetElapsedTime(start);
    }
}

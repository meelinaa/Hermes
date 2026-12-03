using System.Text;
using System.Text.RegularExpressions;
using Hermes.Domain.Services;
using Hermes.Domain.ValueObjects;
using Xunit;

namespace Hermes.UnitTests.Domain.Services;

/// <summary>
/// <see cref="Base32"/>, in which authenticator apps expect the secret, and the <see cref="RecoveryCodes"/>.
/// </summary>
public sealed partial class Base32AndRecoveryCodesTests
{
    /// <summary>
    /// The test values of RFC 4648, section 10, without "=".
    /// </summary>
    [Theory]
    [InlineData("", "")]
    [InlineData("f", "MY")]
    [InlineData("fo", "MZXQ")]
    [InlineData("foo", "MZXW6")]
    [InlineData("foob", "MZXW6YQ")]
    [InlineData("fooba", "MZXW6YTB")]
    [InlineData("foobar", "MZXW6YTBOI")]
    public void Encode_Should_MatchRfc4648(string text, string expected) =>
        Assert.Equal(expected, Base32.Encode(Encoding.ASCII.GetBytes(text)));

    /// <summary>
    /// A secret of 20 bytes has 32 characters. All bytes count, also the high bits of long inputs.
    /// </summary>
    [Fact]
    public void Encode_Should_KeepAllBits()
    {
        byte[] ones = [.. Enumerable.Repeat((byte)0xFF, 20)];

        Assert.Equal(new string('7', 32), Base32.Encode(ones));
        Assert.Equal("AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAB", Base32.Encode([.. new byte[19], 1]));
    }

    /// <summary>
    /// There are 10 different codes in groups of four, e.g. "ABCD-EFGH-IJKL-MNOP", and the database only gets their hashes.
    /// </summary>
    [Fact]
    public void Create_Should_ReturnTenDifferentCodesAndTheirHashes()
    {
        (IReadOnlyList<string> codes, IReadOnlyList<string> hashes) = RecoveryCodes.Create(new UserId(5));

        Assert.Equal(10, codes.Count);
        Assert.All(codes, code => Assert.Matches(CodeFormat(), code));
        Assert.Equal(codes.Count, codes.Distinct().Count());
        Assert.Equal([.. codes.Select(code => RecoveryCodes.Hash(new UserId(5), RecoveryCodes.Normalize(code)!))], hashes);
        Assert.All(hashes, hash => Assert.Matches("^[0-9A-F]{64}$", hash));
    }

    /// <summary>
    /// Codes can be typed with small letters, spaces, or without dashes.
    /// </summary>
    [Theory]
    [InlineData("ABCD-EFGH-IJKL-MNOP", "ABCDEFGHIJKLMNOP")]
    [InlineData("abcd efgh ijkl mnop", "ABCDEFGHIJKLMNOP")]
    [InlineData("ABCDEFGHIJKLMNOP", "ABCDEFGHIJKLMNOP")]
    [InlineData("ABCD-EFGH-IJKL-MNO", null)]
    [InlineData("ABCD-EFGH-IJKL-MNOPQ", null)]
    [InlineData("ABCD-EFGH-IJKL-MN01", null)]
    [InlineData("123456", null)]
    [InlineData(null, null)]
    public void Normalize_Should_AcceptCommonSpellings(string? input, string? expected) =>
        Assert.Equal(expected, RecoveryCodes.Normalize(input));

    /// <summary>
    /// The same code of another user has another hash, so codes cannot be used in other accounts.
    /// </summary>
    [Fact]
    public void Hash_Should_DependOnUser() =>
        Assert.NotEqual(RecoveryCodes.Hash(new UserId(1), "ABCDEFGHIJKLMNOP"), RecoveryCodes.Hash(new UserId(2), "ABCDEFGHIJKLMNOP"));

    [GeneratedRegex("^[A-Z2-7]{4}-[A-Z2-7]{4}-[A-Z2-7]{4}-[A-Z2-7]{4}$")]
    private static partial Regex CodeFormat();
}

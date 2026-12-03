using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Hermes.Domain.ValueObjects;

namespace Hermes.Domain.Services;

/// <summary>
/// Recovery codes for two-factor sign-in, if the phone with the authenticator app is lost. Each one works once.
/// </summary>
/// <remarks>
/// A code has 80 random bits, so its hash does not need a secret key: nobody can try all codes, even with a copy of the
/// database. Without a key, the codes also still work after the key that encrypts the secrets of the apps has changed. Then
/// they are the way back into the account.
/// </remarks>
public static class RecoveryCodes
{
    /// <summary>How many codes a user gets.</summary>
    public const int COUNT = 10;

    /// <summary>The characters of a code without dashes: 16 of <see cref="Base32.ALPHABET"/>, 80 bits.</summary>
    public const int LENGTH = 16;

    private const int RANDOM_BYTES = LENGTH * 5 / 8;

    /// <summary>
    /// Creates new codes.
    /// </summary>
    /// <param name="userId">The user, whose ID is part of each hash.</param>
    /// <returns>The codes for the user, e.g. "ABCD-EFGH-IJKL-MNOP", and their hashes for the database.</returns>
    public static (IReadOnlyList<string> Codes, IReadOnlyList<string> Hashes) Create(UserId userId)
    {
        List<string> codes = [];
        List<string> hashes = [];
        for (int i = 0; i < COUNT; i++)
        {
            string code = Base32.Encode(RandomNumberGenerator.GetBytes(RANDOM_BYTES));
            codes.Add(string.Join("-", code.Chunk(4).Select(part => new string(part))));
            hashes.Add(Hash(userId, code));
        }

        return (codes, hashes);
    }

    /// <summary>
    /// Brings an entered code into the stored form: capital letters without dashes and spaces.
    /// </summary>
    /// <param name="input">What the user entered.</param>
    /// <returns>The code, or <see langword="null"/> if it cannot be a recovery code.</returns>
    public static string? Normalize(string? input)
    {
        if (input is null)
            return null;

        string code = new([.. input.Where(character => character is not ('-' or ' '))]);
        code = code.ToUpperInvariant();
        return code.Length == LENGTH && code.All(Base32.ALPHABET.Contains) ? code : null;
    }

    /// <summary>
    /// Returns the hash of a code, as stored in the database.
    /// </summary>
    /// <param name="userId">The user.</param>
    /// <param name="normalizedCode">The code from <see cref="Normalize"/>.</param>
    /// <returns>64 hexadecimal digits.</returns>
    public static string Hash(UserId userId, string normalizedCode) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(
            string.Create(CultureInfo.InvariantCulture, $"Hermes recovery code:{userId.Value}:{normalizedCode}"))));
}

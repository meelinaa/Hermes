using System.Text;

namespace Hermes.Domain.Services;

/// <summary>
/// Base32 (RFC 4648) without padding, in which authenticator apps expect the secret. It only uses capital letters and the
/// digits 2 to 7, so it can be typed in without confusing 0 and O or 1 and I.
/// </summary>
public static class Base32
{
    /// <summary>The 32 characters, in their order.</summary>
    public const string ALPHABET = "ABCDEFGHIJKLMNOPQRSTUVWXYZ234567";

    /// <summary>
    /// Encodes bytes, 5 bits per character.
    /// </summary>
    /// <param name="data">The bytes.</param>
    /// <returns>The text without "=" at the end.</returns>
    public static string Encode(ReadOnlySpan<byte> data)
    {
        StringBuilder text = new((data.Length * 8 + 4) / 5);
        int buffer = 0;
        int bits = 0;
        foreach (byte value in data)
        {
            // Only the last 12 bits are still needed.
            buffer = ((buffer << 8) | value) & 0xFFFF;
            bits += 8;
            while (bits >= 5)
            {
                bits -= 5;
                text.Append(ALPHABET[(buffer >> bits) & 0x1F]);
            }
        }

        if (bits > 0)
            text.Append(ALPHABET[(buffer << (5 - bits)) & 0x1F]);

        return text.ToString();
    }
}

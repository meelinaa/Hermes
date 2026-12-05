namespace Hermes.Domain.Services;

/// <summary>
/// One-time codes of authenticator apps (TOTP, RFC 6238): 6 digits, a new one every 30 seconds, HMAC-SHA1. These are the
/// settings that every authenticator app supports.
/// </summary>
public static class Totp
{
    /// <summary>The number of digits of a code.</summary>
    public const int DIGITS = 6;

    /// <summary>How long a code is shown, in seconds.</summary>
    public const int PERIOD_SECONDS = 30;

    /// <summary>The length of a secret in bytes (160 bits, as RFC 4226 recommends).</summary>
    public const int SECRET_BYTES = 20;

    /// <summary>
    /// How many periods a code may be older or newer than the current one. The clock of a phone may be a bit off, and typing
    /// the code takes time.
    /// </summary>
    public const int ALLOWED_DRIFT = 1;

    // The codes have DIGITS digits, also with zeros at the start.
    private static readonly int _modulus = (int)Math.Pow(10, DIGITS);
    private static readonly string _format = "D" + DIGITS.ToString(CultureInfo.InvariantCulture);

    /// <summary>
    /// Returns the number of the period that contains this moment, counted from 1970.
    /// </summary>
    /// <param name="utc">The moment in UTC.</param>
    public static long GetTimeStep(DateTime utc) =>
        (long)Math.Floor((DateTime.SpecifyKind(utc, DateTimeKind.Utc) - DateTime.UnixEpoch).TotalSeconds / PERIOD_SECONDS);

    /// <summary>
    /// Computes the code of one period (RFC 4226, section 5.3).
    /// </summary>
    /// <param name="secret">The shared secret.</param>
    /// <param name="timeStep">The number of the period.</param>
    /// <returns>The code with leading zeros, e.g. "005924".</returns>
    public static string ComputeCode(ReadOnlySpan<byte> secret, long timeStep)
    {
        Span<byte> counter = stackalloc byte[sizeof(long)];
        BinaryPrimitives.WriteInt64BigEndian(counter, timeStep);
        Span<byte> hash = stackalloc byte[HMACSHA1.HashSizeInBytes];
#pragma warning disable CA5350 // TOTP is defined with HMAC-SHA1, which is still secure as a MAC. Apps do not support others reliably.
        HMACSHA1.HashData(secret, counter, hash);
#pragma warning restore CA5350

        int offset = hash[^1] & 0x0F;
        int binary = BinaryPrimitives.ReadInt32BigEndian(hash.Slice(offset, 4)) & 0x7FFF_FFFF;
        return (binary % _modulus).ToString(_format, CultureInfo.InvariantCulture);
    }

    /// <summary>
    /// Finds the period of a code, within <see cref="ALLOWED_DRIFT"/> of the current one. A period that was already used
    /// does not count, so a code that somebody saw cannot be used again.
    /// </summary>
    /// <param name="secret">The shared secret.</param>
    /// <param name="code">The code that was entered.</param>
    /// <param name="nowUtc">The current time.</param>
    /// <param name="lastUsedTimeStep">The period of the last code that was accepted, or <see langword="null"/>.</param>
    /// <returns>The period of the code, or <see langword="null"/> if it is wrong, too old, or already used.</returns>
    public static long? FindTimeStep(ReadOnlySpan<byte> secret, string code, DateTime nowUtc, long? lastUsedTimeStep)
    {
        ArgumentNullException.ThrowIfNull(code);
        if (code.Length != DIGITS || !code.All(char.IsAsciiDigit))
            return null;

        long current = GetTimeStep(nowUtc);
        long? found = null;
        for (long step = current - ALLOWED_DRIFT; step <= current + ALLOWED_DRIFT; step++)
        {
            // Compares all candidates in the same time, so the duration does not show which one matched.
            bool matches = CryptographicOperations.FixedTimeEquals(
                Encoding.ASCII.GetBytes(ComputeCode(secret, step)), Encoding.ASCII.GetBytes(code));
            if (matches && step > (lastUsedTimeStep ?? long.MinValue))
                found ??= step;
        }

        return found;
    }
}

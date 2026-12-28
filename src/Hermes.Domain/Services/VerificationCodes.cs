namespace Hermes.Domain.Services;

/// <summary>
/// The codes that verify an email address. The worker creates them and sends them by mail, and the API checks them. Only
/// their hash is stored, so both must write a code the same way.
/// </summary>
public static class VerificationCodes
{
    /// <summary>The number of digits.</summary>
    public const int DIGITS = 6;

    /// <summary>How many minutes a code is valid. The mail says so.</summary>
    public const int VALIDITY_MINUTES = 15;

    /// <summary>The highest code, 999999 for six digits.</summary>
    public static readonly int MaxValue = (int)Math.Pow(10, DIGITS) - 1;

    private static readonly string _format = "D" + DIGITS.ToString(CultureInfo.InvariantCulture);

    /// <summary>
    /// Writes a code with zeros at the start, e.g. "001234", like the mail shows it and its hash expects it.
    /// </summary>
    /// <param name="code">A code from 0 to <see cref="MaxValue"/>.</param>
    /// <returns>The code with <see cref="DIGITS"/> digits.</returns>
    public static string Format(int code) => code.ToString(_format, CultureInfo.InvariantCulture);
}

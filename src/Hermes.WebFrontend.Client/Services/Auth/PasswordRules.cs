using System.Text;

namespace Hermes.WebFrontend.Client.Services.Auth;

/// <summary>
/// The rules for new passwords, both when registering and when changing the password.
/// </summary>
public static class PasswordRules
{
    /// <summary>
    /// All rules as one sentence, e.g. for error messages.
    /// </summary>
    public const string DESCRIPTION = "8 bis 72 Zeichen, Groß- und Kleinbuchstaben, mindestens eine Zahl und ein Symbol";

    private const int MIN_LENGTH = 8;

    /// <summary>
    /// The limit of the API. In UTF-8, an umlaut has two bytes and most emojis have four.
    /// </summary>
    private const int MAX_BYTES = 72;

    /// <summary>Checks the minimum length.</summary>
    public static bool IsLongEnough(string password) => password.Length >= MIN_LENGTH;

    /// <summary>Checks the maximum length.</summary>
    public static bool IsShortEnough(string password) => Encoding.UTF8.GetByteCount(password) <= MAX_BYTES;

    /// <summary>Checks for both uppercase and lowercase letters.</summary>
    public static bool HasUpperAndLowerCase(string password) => password.Any(char.IsUpper) && password.Any(char.IsLower);

    /// <summary>Checks for a digit.</summary>
    public static bool HasDigit(string password) => password.Any(char.IsDigit);

    /// <summary>Checks for a punctuation character or symbol.</summary>
    public static bool HasSymbol(string password) => password.Any(static c => char.IsPunctuation(c) || char.IsSymbol(c));

    /// <summary>Checks all rules.</summary>
    public static bool AreMet(string password) =>
        IsLongEnough(password) && IsShortEnough(password) && HasUpperAndLowerCase(password) && HasDigit(password) && HasSymbol(password);
}

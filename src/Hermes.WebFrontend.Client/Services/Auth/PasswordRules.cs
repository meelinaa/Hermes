namespace Hermes.WebFrontend.Client.Services.Auth;

/// <summary>
/// The rules for new passwords, both when registering and when changing the password.
/// </summary>
public static class PasswordRules
{
    /// <summary>
    /// All rules as one sentence, e.g. for error messages.
    /// </summary>
    public static string Description { get; } =
        $"{UserLimitConstants.MIN_PASSWORD_LENGTH} bis {UserLimitConstants.MAX_PASSWORD_BYTES} Zeichen, Groß- und Kleinbuchstaben, mindestens eine Zahl und ein Symbol";

    /// <summary>Checks the minimum length.</summary>
    public static bool IsLongEnough(string password) => password.Length >= UserLimitConstants.MIN_PASSWORD_LENGTH;

    /// <summary>Checks the maximum length.</summary>
    public static bool IsShortEnough(string password) => Encoding.UTF8.GetByteCount(password) <= UserLimitConstants.MAX_PASSWORD_BYTES;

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

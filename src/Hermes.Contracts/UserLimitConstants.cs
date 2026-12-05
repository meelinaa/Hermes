namespace Hermes.Contracts;

/// <summary>
/// Limits for users and their accounts. The API rejects other values, and the app does not offer them or explains them.
/// </summary>
public static class UserLimitConstants
{
    /// <summary>Maximum number of characters of the name.</summary>
    public const int MAX_NAME_LENGTH = 100;

    /// <summary>Maximum number of characters of the email address. Longer addresses cannot receive mails (RFC 5321).</summary>
    public const int MAX_EMAIL_LENGTH = 254;

    /// <summary>Minimum number of characters of a new password.</summary>
    public const int MIN_PASSWORD_LENGTH = 8;

    /// <summary>
    /// Maximum number of bytes of a new password in UTF-8. BCrypt ignores everything after that, so any ending would be
    /// accepted when signing in. An umlaut has two bytes and most emojis have four. The app has no maxlength for passwords,
    /// because browsers would cut off a long one that was pasted, without telling the user.
    /// </summary>
    public const int MAX_PASSWORD_BYTES = 72;

    /// <summary>
    /// The longest code for two-factor sign-in that is accepted: a recovery code has 16 characters and 3 dashes. Spaces are
    /// allowed as well, e.g. "123 456".
    /// </summary>
    public const int MAX_TWO_FACTOR_CODE_LENGTH = 32;

    /// <summary>How many minutes the link in a mail for a new password works.</summary>
    public const int PASSWORD_RESET_LINK_VALIDITY_MINUTES = 60;
}

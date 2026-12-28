namespace Hermes.Domain.Enums;

/// <summary>
/// What a mail with a secret is for. Each kind has its own limits, so requests for one kind cannot block the other one,
/// e.g. somebody who asks for many password resets for another person's address.
/// </summary>
public enum VerificationMailKind
{
    /// <summary>A code that confirms the email address.</summary>
    EmailVerification = 0,

    /// <summary>A link that sets a new password.</summary>
    PasswordReset = 1,
}

namespace Hermes.Application.Errors.Users;

/// <summary>
/// Error representing an invalid, expired, or missing code from the verification mail.
/// Maps to HTTP 400 Bad Request.
/// </summary>
/// <remarks>
/// Initializes a new instance of the <see cref="VerificationCodeMismatchError"/> class.
/// </remarks>
/// <param name="message">Optional custom message describing the verification mismatch.</param>
public sealed class VerificationCodeMismatchError(string message = "Verification code does not match, has expired, or is missing.") : DomainError(message)
{
}

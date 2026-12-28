namespace Hermes.Application.Errors.Users;

/// <summary>
/// Error representing a request for a verification code although the email address is already verified.
/// Maps to HTTP 409 Conflict with custom Problem Type (https://hermes.dev/problems/email-already-verified).
/// </summary>
/// <remarks>
/// Initializes a new instance of the <see cref="EmailAlreadyVerifiedError"/> class.
/// </remarks>
public sealed class EmailAlreadyVerifiedError() : DomainError("The email address is already verified.")
{
}

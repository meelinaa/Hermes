namespace Hermes.Application.Errors.Users;

/// <summary>
/// Error representing an action that requires a verified email address, such as activating a newsletter subscription.
/// Maps to HTTP 403 Forbidden with custom Problem Type (https://hermes.dev/problems/email-not-verified).
/// </summary>
/// <remarks>
/// Initializes a new instance of the <see cref="EmailNotVerifiedError"/> class.
/// </remarks>
public sealed class EmailNotVerifiedError() : DomainError("Verify your email address before activating a newsletter subscription.")
{
}

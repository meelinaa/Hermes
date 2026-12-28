namespace Hermes.Application.Errors.Users;

/// <summary>
/// Error representing a collision when an email address is already registered in the system.
/// Maps to HTTP 409 Conflict with custom Problem Type (https://hermes.dev/problems/email-already-exists).
/// </summary>
/// <remarks>
/// Initializes a new instance of the <see cref="DuplicateEmailError"/> class.
/// </remarks>
/// <param name="email">The duplicate email address.</param>
public sealed class DuplicateEmailError(string email) : DomainError($"A user with email '{email}' already exists.")
{
}

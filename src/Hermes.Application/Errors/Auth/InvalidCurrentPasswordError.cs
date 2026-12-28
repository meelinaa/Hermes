namespace Hermes.Application.Errors.Auth;

/// <summary>
/// Error representing an authentication failure when the provided current password does not match the stored hash.
/// Maps to HTTP 400 Bad Request with custom Problem Type (https://hermes.dev/problems/wrong-current-password).
/// </summary>
/// <remarks>
/// Initializes a new instance of the <see cref="InvalidCurrentPasswordError"/> class.
/// </remarks>
public sealed class InvalidCurrentPasswordError() : DomainError("Current password verification failed.")
{
}

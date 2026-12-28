namespace Hermes.Application.Errors.Auth;

/// <summary>
/// Error representing invalid login credentials (wrong username or password).
/// Maps to HTTP 401 Unauthorized.
/// </summary>
/// <remarks>
/// Initializes a new instance of the <see cref="InvalidCredentialsError"/> class.
/// </remarks>
public sealed class InvalidCredentialsError() : DomainError("Invalid login or password.")
{
}

namespace Hermes.Application.Errors.Auth;

/// <summary>
/// Two-factor sign-in is off, or its setup has not been started. Maps to HTTP 409 with custom Problem Type
/// (https://hermes.dev/problems/authenticator-not-enabled).
/// </summary>
/// <remarks>
/// Initializes a new instance of the <see cref="AuthenticatorNotEnabledError"/> class.
/// </remarks>
/// <param name="message">What is missing.</param>
public sealed class AuthenticatorNotEnabledError(string message) : DomainError(message)
{
}

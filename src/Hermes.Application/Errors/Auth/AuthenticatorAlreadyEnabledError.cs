namespace Hermes.Application.Errors.Auth;

/// <summary>
/// Two-factor sign-in is already on, so it cannot be set up again. Maps to HTTP 409 with custom Problem Type
/// (https://hermes.dev/problems/authenticator-already-enabled).
/// </summary>
/// <remarks>
/// Initializes a new instance of the <see cref="AuthenticatorAlreadyEnabledError"/> class.
/// </remarks>
public sealed class AuthenticatorAlreadyEnabledError() : DomainError("Two-factor sign-in is already turned on.")
{
}

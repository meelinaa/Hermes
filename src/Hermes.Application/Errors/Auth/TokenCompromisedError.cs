namespace Hermes.Application.Errors.Auth;

/// <summary>
/// Error representing a revoked or compromised refresh token replay attack.
/// Maps to HTTP 401 Unauthorized.
/// </summary>
/// <remarks>
/// Initializes a new instance of the <see cref="TokenCompromisedError"/> class.
/// </remarks>
/// <param name="message">The security revocation message.</param>
public sealed class TokenCompromisedError(string message) : DomainError(message)
{
}

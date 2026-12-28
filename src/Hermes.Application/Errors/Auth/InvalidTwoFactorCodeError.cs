namespace Hermes.Application.Errors.Auth;

/// <summary>
/// The code from the authenticator app or the recovery code is wrong, too old, or already used. Maps to HTTP 400 with custom
/// Problem Type (https://hermes.dev/problems/invalid-two-factor-code). Not 401, so the website does not end the session when
/// this happens in the settings.
/// </summary>
/// <remarks>
/// Initializes a new instance of the <see cref="InvalidTwoFactorCodeError"/> class.
/// </remarks>
public sealed class InvalidTwoFactorCodeError() : DomainError("The code is wrong, too old, or was already used.")
{
}

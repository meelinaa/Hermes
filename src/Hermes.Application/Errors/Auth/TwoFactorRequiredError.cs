namespace Hermes.Application.Errors.Auth;

/// <summary>
/// The password is right, but the user has turned on two-factor sign-in and has not entered a code from the authenticator
/// app yet. Maps to HTTP 401 with custom Problem Type (https://hermes.dev/problems/two-factor-required).
/// </summary>
/// <remarks>
/// Initializes a new instance of the <see cref="TwoFactorRequiredError"/> class.
/// </remarks>
public sealed class TwoFactorRequiredError() : DomainError("Enter the code from your authenticator app or a recovery code.")
{
}

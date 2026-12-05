namespace Hermes.Application.DTOs.Authenticator;

/// <summary>
/// Confirms a change of two-factor sign-in with the password and a code.
/// </summary>
public sealed record AuthenticatorConfirmationRequestDto
{
    /// <summary>The password of the user.</summary>
    public required string CurrentPassword { get; init; }

    /// <summary>The code from the app or a recovery code.</summary>
    public required string Code { get; init; }
}

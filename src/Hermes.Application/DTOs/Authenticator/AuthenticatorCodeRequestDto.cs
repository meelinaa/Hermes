namespace Hermes.Application.DTOs.Authenticator;

/// <summary>
/// The first code from the authenticator app, which turns on two-factor sign-in.
/// </summary>
public sealed record AuthenticatorCodeRequestDto
{
    /// <summary>The 6 digits from the app.</summary>
    public required string Code { get; init; }
}

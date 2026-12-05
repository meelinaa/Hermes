namespace Hermes.Application.DTOs.Authenticator;

/// <summary>
/// Starts the setup of an authenticator app.
/// </summary>
public sealed record AuthenticatorSetupRequestDto
{
    /// <summary>The password, because somebody else at an unlocked computer could otherwise lock the user out.</summary>
    public required string CurrentPassword { get; init; }
}

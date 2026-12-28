namespace Hermes.Application.DTOs.Login;

/// <summary>
/// Ends the session of a refresh token. Without one, all sessions of the user end.
/// </summary>
public sealed class LogoutRequestDto
{
    public string? RefreshToken { get; set; }
}

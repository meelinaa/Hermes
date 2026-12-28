namespace Hermes.Application.DTOs.Login;

/// <summary>
/// Exchanges a refresh token for new tokens. Each refresh token only works once.
/// </summary>
public sealed class RefreshRequestDto
{
    public string RefreshToken { get; set; } = string.Empty;
}

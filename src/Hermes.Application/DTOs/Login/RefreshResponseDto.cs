namespace Hermes.Application.DTOs.Login;

/// <summary>
/// The new tokens after a refresh.
/// </summary>
public sealed record RefreshResponseDto(
    bool Success,
    string AccessToken,
    string TokenType,
    DateTimeOffset ExpiresAt,
    string RefreshToken,
    DateTimeOffset RefreshTokenExpiresAt);

namespace Hermes.Application.DTOs.Login;

/// <summary>
/// The answer to a successful sign-in: the user and their tokens.
/// </summary>
public sealed record LoginResponseDto(
    bool Success,
    int UserId,
    string AccessToken,
    string TokenType,
    DateTimeOffset ExpiresAt,
    string RefreshToken,
    DateTimeOffset RefreshTokenExpiresAt);

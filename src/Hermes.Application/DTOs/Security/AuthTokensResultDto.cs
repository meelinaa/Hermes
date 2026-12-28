namespace Hermes.Application.DTOs.Security;

/// <summary>
/// A new access token and the refresh token that belongs to it.
/// </summary>
public sealed record AuthTokensResultDto(
    string AccessToken,
    DateTimeOffset AccessTokenExpiresAtUtc,
    string RefreshToken,
    DateTimeOffset RefreshTokenExpiresAtUtc);

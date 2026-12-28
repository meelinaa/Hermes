namespace Hermes.Application.DTOs.Security;

/// <summary>
/// A signed access token and when it expires.
/// </summary>
public sealed record JwtAccessTokenResultDto(string Token, DateTimeOffset ExpiresAtUtc);

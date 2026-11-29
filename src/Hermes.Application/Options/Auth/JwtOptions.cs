using System.ComponentModel.DataAnnotations;

namespace Hermes.Application.Options.Auth;

/// <summary>
/// Configuration options for JSON Web Token (JWT) issuance and validation.
/// </summary>
public sealed class JwtOptions
{
    public const string SECTION_NAME = "Jwt";

    /// <summary>
    /// 256 bits, as required for HS256.
    /// </summary>
    public const int MIN_SIGNING_KEY_LENGTH = 32;

    [Required(ErrorMessage = "Jwt:Issuer is required.")]
    public string Issuer { get; set; } = null!;

    [Required(ErrorMessage = "Jwt:Audience is required.")]
    public string Audience { get; set; } = null!;

    /// <summary>
    /// Secret for signing access tokens (HS256). Anyone who knows it can log in as any user, so only the API gets it.
    /// </summary>
    [Required(ErrorMessage = "Jwt:SigningKey is required. Use a random value.")]
    [MinLength(MIN_SIGNING_KEY_LENGTH, ErrorMessage = "Jwt:SigningKey must be at least 32 characters long.")]
    public string SigningKey { get; set; } = null!;

    [Range(1, 10080)]
    public int AccessTokenMinutes { get; set; } = 15;

    [Range(1, 365)]
    public int RefreshTokenDays { get; set; } = 14;

    /// <summary>
    /// Absolute maximum session lifetime in days from initial credential authentication.
    /// Prevents indefinite sliding token renewal.
    /// </summary>
    [Range(1, 365)]
    public int MaxSessionDays { get; set; } = 30;
}

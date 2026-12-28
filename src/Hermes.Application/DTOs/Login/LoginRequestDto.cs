namespace Hermes.Application.DTOs.Login;

/// <summary>
/// The address and password for signing in.
/// </summary>
public sealed class LoginRequestDto
{
    public string Email { get; set; } = string.Empty;
    public string Password { get; set; } = string.Empty;

    /// <summary>
    /// The code from the authenticator app or a recovery code. Only needed if the user has turned on two-factor sign-in;
    /// without it, the API answers with the problem type "two-factor-required".
    /// </summary>
    public string? TwoFactorCode { get; set; }
}

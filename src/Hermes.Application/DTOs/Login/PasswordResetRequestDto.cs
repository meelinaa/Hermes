namespace Hermes.Application.DTOs.Login;

/// <summary>
/// Sets a new password with the user and the secret from the link in the mail.
/// </summary>
public sealed class PasswordResetRequestDto
{
    /// <summary>The user from the link.</summary>
    public int UserId { get; set; }

    /// <summary>The secret from the link.</summary>
    public string Token { get; set; } = string.Empty;

    /// <summary>The new password.</summary>
    public string NewPassword { get; set; } = string.Empty;
}

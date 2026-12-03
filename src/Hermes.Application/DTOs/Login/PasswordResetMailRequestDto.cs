namespace Hermes.Application.DTOs.Login;

/// <summary>
/// Asks for a mail with a link for a new password ("forgot password").
/// </summary>
public sealed class PasswordResetMailRequestDto
{
    /// <summary>The address of the account.</summary>
    public string Email { get; set; } = string.Empty;
}

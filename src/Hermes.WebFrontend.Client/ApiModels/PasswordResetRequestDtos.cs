namespace Hermes.WebFrontend.Client.ApiModels;

/// <summary>Body for <c>POST /api/v1/auth/password-reset-mails</c> ("forgot password").</summary>
public sealed class PasswordResetMailRequestDto
{
    public string Email { get; set; } = string.Empty;
}

/// <summary>Body for <c>POST /api/v1/auth/password-resets</c>: the user and the secret from the link, and the new password.</summary>
public sealed class PasswordResetRequestDto
{
    public int UserId { get; set; }

    public string Token { get; set; } = string.Empty;

    public string NewPassword { get; set; } = string.Empty;
}

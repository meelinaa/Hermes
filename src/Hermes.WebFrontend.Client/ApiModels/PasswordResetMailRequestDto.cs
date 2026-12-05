namespace Hermes.WebFrontend.Client.ApiModels;

/// <summary>Body for <c>POST /api/v1/auth/password-reset-mails</c> ("forgot password").</summary>
public sealed class PasswordResetMailRequestDto
{
    public string Email { get; set; } = string.Empty;
}

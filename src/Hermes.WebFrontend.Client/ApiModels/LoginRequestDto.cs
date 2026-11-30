namespace Hermes.WebFrontend.Client.ApiModels;

/// <summary>Credentials for <c>POST /session</c>.</summary>
public sealed class LoginRequestDto
{
    public string Email { get; set; } = string.Empty;

    public string Password { get; set; } = string.Empty;
}

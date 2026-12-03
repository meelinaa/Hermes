using System.Text.Json.Serialization;

namespace Hermes.WebFrontend.Client.ApiModels;

/// <summary>Credentials for <c>POST /session</c>.</summary>
public sealed class LoginRequestDto
{
    public string Email { get; set; } = string.Empty;

    public string Password { get; set; } = string.Empty;

    /// <summary>The code from the authenticator app or a recovery code, only for users with two-factor sign-in.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? TwoFactorCode { get; set; }
}

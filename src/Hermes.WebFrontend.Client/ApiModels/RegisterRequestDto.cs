using System.Text.Json.Serialization;

namespace Hermes.WebFrontend.Client.ApiModels;

/// <summary>Body for <c>POST /api/v1/users</c> (registration).</summary>
public sealed class RegisterRequestDto
{
    public string Name { get; set; } = string.Empty;

    public string Email { get; set; } = string.Empty;

    public string Password { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the time zone of the browser (IANA), or <see langword="null"/> if it has no IANA name. Then it is left out,
    /// and the API uses the time zone of the server.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? TimeZone { get; set; }
}

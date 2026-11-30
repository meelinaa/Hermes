using System.Buffers.Text;
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using Hermes.WebFrontend.Client.Model;

namespace Hermes.WebFrontend.Session;

/// <summary>
/// The parts of an access token that the website needs. Only the API checks the signature. If visitors manipulate their own
/// cookie, this only changes what they see themselves.
/// </summary>
internal sealed record AccessToken(
    [property: JsonPropertyName("sub")] string? Subject,
    [property: JsonPropertyName("name")] string? Name,
    [property: JsonPropertyName("exp")] long ExpiresAtUnixSeconds)
{
    /// <returns>The content, or <see langword="null"/> if the text is not an access token.</returns>
    public static AccessToken? TryRead(string? token)
    {
        if (token?.Split('.') is not [_, string payload, _])
            return null;

        try
        {
            return JsonSerializer.Deserialize<AccessToken>(Base64Url.DecodeFromChars(payload));
        }
        catch (Exception exception) when (exception is FormatException or JsonException)
        {
            return null;
        }
    }

    public bool IsValidAt(DateTimeOffset time) => ExpiresAtUnixSeconds > time.ToUnixTimeSeconds();

    /// <returns>The user, or <see langword="null"/> if the token has no valid user ID.</returns>
    public SessionUserDto? GetUser() =>
        int.TryParse(Subject, NumberStyles.None, CultureInfo.InvariantCulture, out int userId) ? new SessionUserDto(userId, Name) : null;
}

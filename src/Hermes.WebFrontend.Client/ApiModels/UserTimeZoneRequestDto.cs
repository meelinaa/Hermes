namespace Hermes.WebFrontend.Client.ApiModels;

/// <summary>
/// The new time zone of the user.
/// </summary>
public sealed class UserTimeZoneRequestDto
{
    /// <summary>Gets or sets the IANA name, e.g. "Europe/Berlin".</summary>
    public string TimeZone { get; set; } = string.Empty;
}

namespace Hermes.Application.DTOs.User;

/// <summary>
/// The new time zone of a user.
/// </summary>
public sealed class UserTimeZoneRequestDto
{
    /// <summary>
    /// Gets or sets the IANA name of the time zone, e.g. "Europe/Berlin". Browsers return it with
    /// <c>Intl.DateTimeFormat().resolvedOptions().timeZone</c>.
    /// </summary>
    public string TimeZone { get; set; } = string.Empty;
}

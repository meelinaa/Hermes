namespace Hermes.Application.DTOs.User;

/// <summary>
/// Request payload for registering a new user.
/// </summary>
public class RegisterUserRequestDto
{
    /// <summary>
    /// Gets or sets the name of the user.
    /// </summary>
    public required string Name { get; set; }

    /// <summary>
    /// Gets or sets the email address of the user.
    /// </summary>
    public required string Email { get; set; }

    /// <summary>
    /// Gets or sets the password of the user.
    /// </summary>
    public required string Password { get; set; }

    /// <summary>
    /// Gets or sets the time zone of the user as an IANA name, e.g. "Europe/Berlin", or <see langword="null"/> for the one of
    /// the server. The website sends the one of the browser.
    /// </summary>
    public string? TimeZone { get; set; }
}

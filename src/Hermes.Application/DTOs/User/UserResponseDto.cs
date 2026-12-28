namespace Hermes.Application.DTOs.User;

/// <summary>
/// The profile of a user, as the API returns it.
/// </summary>
public sealed record UserResponseDto
{
    public int UserId { get; init; }

    public string Name { get; init; } = string.Empty;

    public string Email { get; init; } = string.Empty;

    public bool IsEmailVerified { get; init; }

    /// <summary>
    /// Gets the time zone of the user as an IANA name, e.g. "Europe/Berlin". The send times of the newsletters apply in it.
    /// Users who have not chosen one get the time zone of the server.
    /// </summary>
    public string TimeZone { get; init; } = string.Empty;
}

namespace Hermes.Application.DTOs.User;

/// <summary>
/// Confirms that the account should be deleted, because somebody else may be using the session.
/// </summary>
public sealed record DeleteUserRequestDto
{
    public required string CurrentPassword { get; init; }
}

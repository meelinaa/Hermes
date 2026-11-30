namespace Hermes.WebFrontend.Client.ApiModels;

/// <summary>
/// Confirms that the account should be deleted.
/// </summary>
/// <param name="CurrentPassword">The user's password.</param>
public sealed record DeleteUserRequestDto(string CurrentPassword);

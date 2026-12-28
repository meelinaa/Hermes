namespace Hermes.WebFrontend.Session;

/// <summary>
/// The parts of the API's response to signing in or renewing the session that the website needs.
/// </summary>
internal sealed record SessionTokens(string AccessToken, string RefreshToken, DateTimeOffset RefreshTokenExpiresAt);

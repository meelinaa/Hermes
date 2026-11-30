namespace Hermes.WebFrontend.Client.Model;

/// <summary>
/// Who is signed in. The app gets this from the website, because it cannot read the tokens itself.
/// </summary>
public sealed record SessionUserDto(int UserId, string? Name);

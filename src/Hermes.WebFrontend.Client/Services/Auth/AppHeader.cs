namespace Hermes.WebFrontend.Client.Services.Auth;

/// <summary>
/// The header that the app sends with all its requests. The website only uses the visitor's session if a request contains
/// it. Other websites cannot add it, so they cannot use the session. The cookies alone would not be enough, because
/// browsers also send them with requests from subdomains and other ports of the same computer.
/// </summary>
public static class AppHeader
{
    public const string NAME = "X-Hermes-App";
    public const string VALUE = "1";
}

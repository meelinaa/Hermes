namespace Hermes.Contracts;

/// <summary>
/// Paths of pages of the website, relative to <c>HermesSite:PublicBaseUrl</c>. Links in mails and on the pages of the API
/// lead to them, and the app uses them as routes.
/// </summary>
public static class WebsitePathConstants
{
    /// <summary>The page for a new password. The link in the mail opens it.</summary>
    public const string RESET_PASSWORD = "/reset-password";

    /// <summary>The settings of the account, e.g. to verify the email address.</summary>
    public const string USER_SETTINGS = "/user-settings";

    /// <summary>The list of the newsletters, where they can be changed.</summary>
    public const string NEWS_SETTINGS = "/news-settings";
}

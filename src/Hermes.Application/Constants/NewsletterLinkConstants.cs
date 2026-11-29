namespace Hermes.Application.Constants;

/// <summary>
/// Paths used by the links in newsletter mails.
/// Shared by the worker, which builds the links, and the API, which serves the unsubscribe route.
/// </summary>
public static class NewsletterLinkConstants
{
    /// <summary>
    /// API route behind the signed unsubscribe link, relative to <c>HermesSite:ApiBaseUrl</c>.
    /// Must stay stable: mails that were already sent keep pointing to it.
    /// </summary>
    public const string UNSUBSCRIBE_PATH = "api/v1/newsletter-subscriptions/unsubscribe";

    /// <summary>
    /// Query parameter that carries the signed token. A query parameter keeps the token out of request logs, which only record the path.
    /// </summary>
    public const string UNSUBSCRIBE_TOKEN_PARAMETER = "token";

    /// <summary>
    /// Frontend page for managing newsletter subscriptions, relative to <c>HermesSite:PublicBaseUrl</c>.
    /// </summary>
    public const string SETTINGS_PATH = "news-settings";
}

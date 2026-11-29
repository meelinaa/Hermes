namespace Hermes.Api.Constants;

/// <summary>
/// Stable <c>ProblemDetails.Type</c> URIs consumed by HTTP clients.
/// </summary>
public static class HermesProblemTypeConstants
{
    /// <summary>
    /// Type URI for wrong current password errors.
    /// </summary>
    public const string WRONG_CURRENT_PASSWORD = "https://hermes.dev/problems/wrong-current-password";

    /// <summary>
    /// Type URI for actions that require a verified email address, such as activating a newsletter subscription.
    /// </summary>
    public const string EMAIL_NOT_VERIFIED = "https://hermes.dev/problems/email-not-verified";

    /// <summary>
    /// Type URI for creating more newsletter subscriptions than allowed per user.
    /// </summary>
    public const string SUBSCRIPTION_LIMIT_REACHED = "https://hermes.dev/problems/subscription-limit-reached";

    /// <summary>
    /// Type URI for requesting another verification mail although too many were sent recently.
    /// </summary>
    public const string VERIFICATION_MAIL_LIMIT_REACHED = "https://hermes.dev/problems/verification-mail-limit-reached";

    /// <summary>
    /// Type URI for a live news search after the daily limit has been reached.
    /// </summary>
    public const string NEWS_PREVIEW_LIMIT_REACHED = "https://hermes.dev/problems/news-preview-limit-reached";

    /// <summary>
    /// Type URI for a live news search that failed because the news API did not work or its key is missing.
    /// </summary>
    public const string NEWS_SEARCH_UNAVAILABLE = "https://hermes.dev/problems/news-search-unavailable";

    /// <summary>
    /// Type URI for a live news search without a keyword, category, or country.
    /// </summary>
    public const string NEWS_SEARCH_FILTER_REQUIRED = "https://hermes.dev/problems/news-search-filter-required";
}

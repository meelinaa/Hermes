namespace Hermes.WebFrontend.Client.ApiModels;

/// <summary>RFC 7807 <c>ProblemDetails.Type</c> values mirrored from the API for client handling.</summary>
public static class HermesApiProblemTypeConstants
{
    /// <summary>The current password, which confirms an important change, is wrong.</summary>
    public const string WRONG_CURRENT_PASSWORD = "https://hermes.dev/problems/wrong-current-password";

    /// <summary>Another user already has this email address.</summary>
    public const string EMAIL_ALREADY_EXISTS = "https://hermes.dev/problems/email-already-exists";

    /// <summary>The email address is already verified, so no code is needed.</summary>
    public const string EMAIL_ALREADY_VERIFIED = "https://hermes.dev/problems/email-already-verified";

    /// <summary>Activating a newsletter subscription requires a verified email address.</summary>
    public const string EMAIL_NOT_VERIFIED = "https://hermes.dev/problems/email-not-verified";

    /// <summary>The user already has the maximum number of newsletter subscriptions.</summary>
    public const string SUBSCRIPTION_LIMIT_REACHED = "https://hermes.dev/problems/subscription-limit-reached";

    /// <summary>Too many verification mails were sent recently; <c>Retry-After</c> contains the wait time.</summary>
    public const string VERIFICATION_MAIL_LIMIT_REACHED = "https://hermes.dev/problems/verification-mail-limit-reached";

    /// <summary>The daily limit for live searches is reached; <c>Retry-After</c> contains the time until it is reset.</summary>
    public const string NEWS_PREVIEW_LIMIT_REACHED = "https://hermes.dev/problems/news-preview-limit-reached";

    /// <summary>A live search failed because the news API did not work or its key is missing.</summary>
    public const string NEWS_SEARCH_UNAVAILABLE = "https://hermes.dev/problems/news-search-unavailable";

    /// <summary>A live search or an active subscription needs a keyword.</summary>
    public const string NEWS_KEYWORD_REQUIRED = "https://hermes.dev/problems/news-keyword-required";

    /// <summary>The languages or countries of a live search or an active subscription are not supported.</summary>
    public const string UNSUPPORTED_NEWS_FILTER = "https://hermes.dev/problems/unsupported-news-filter";

    /// <summary>The link for a new password is wrong, expired, already used, or replaced by a newer one.</summary>
    public const string PASSWORD_RESET_LINK_INVALID = "https://hermes.dev/problems/password-reset-link-invalid";
}

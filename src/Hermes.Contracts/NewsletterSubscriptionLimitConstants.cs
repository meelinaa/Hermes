namespace Hermes.Contracts;

/// <summary>
/// Limits for newsletters and live searches. Without them, a small request could store many megabytes and need a lot of
/// memory (H10). The API rejects larger values, and the app does not offer them.
/// </summary>
public static class NewsletterSubscriptionLimitConstants
{
    /// <summary>Maximum number of send times per newsletter. Limits how many mails a single newsletter can trigger.</summary>
    public const int MAX_SEND_TIMES = 24;

    /// <summary>Maximum number of keywords per newsletter or live search.</summary>
    public const int MAX_KEYWORDS = 20;

    /// <summary>Maximum number of characters per keyword.</summary>
    public const int MAX_KEYWORD_LENGTH = 100;

    /// <summary>Maximum number of characters of all keywords in a live search.</summary>
    public const int MAX_SEARCH_LENGTH = 200;
}

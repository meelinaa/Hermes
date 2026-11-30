namespace Hermes.WebFrontend.Client.ApiModels;

/// <summary>Newsletter subscription limits mirrored from the API, so the UI does not offer values the API rejects.</summary>
public static class NewsletterSubscriptionLimitConstants
{
    /// <summary>Maximum number of send times per subscription.</summary>
    public const int MAX_SEND_TIMES = 24;

    /// <summary>Maximum number of keywords per subscription.</summary>
    public const int MAX_KEYWORDS = 20;

    /// <summary>Maximum number of characters per keyword.</summary>
    public const int MAX_KEYWORD_LENGTH = 100;

    /// <summary>Maximum number of characters of all keywords in a live search.</summary>
    public const int MAX_SEARCH_LENGTH = 200;
}

namespace Hermes.WebFrontend.Client.ApiModels;

/// <summary>Newsletter subscription limits mirrored from the API, so the UI does not offer values the API rejects.</summary>
public static class NewsletterSubscriptionLimitConstants
{
    /// <summary>Maximum number of send times per subscription.</summary>
    public const int MAX_SEND_TIMES = 24;
}

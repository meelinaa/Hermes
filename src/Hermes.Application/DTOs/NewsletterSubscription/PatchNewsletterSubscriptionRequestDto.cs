namespace Hermes.Application.DTOs.NewsletterSubscription;

/// <summary>
/// Turns a newsletter subscription on or off. Everything else stays unchanged.
/// </summary>
public sealed record PatchNewsletterSubscriptionRequestDto
{
    /// <summary>
    /// Whether the subscription sends newsletters.
    /// </summary>
    public required bool IsEnabled { get; init; }
}

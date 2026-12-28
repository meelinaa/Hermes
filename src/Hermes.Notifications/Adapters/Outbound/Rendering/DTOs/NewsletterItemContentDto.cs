namespace Hermes.Notifications.Adapters.Outbound.Rendering.DTOs;

/// <summary>
/// Data transfer object for rendering individual newsletter article item content.
/// </summary>
public sealed record NewsletterItemContentDto(
    string Category,
    string Title,
    string Content,
    string Url,
    string ImageUrl);

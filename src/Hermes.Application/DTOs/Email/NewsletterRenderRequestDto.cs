namespace Hermes.Application.DTOs.Email;

/// <summary>
/// Data needed by the renderer to produce a complete newsletter.
/// Defined in Application so the interface stays infrastructure-agnostic.
/// </summary>
/// <param name="UserDisplayName">Optional display name of the newsletter recipient.</param>
/// <param name="LocalTime">The current time in the time zone of the newsletters, for the date and the greeting.</param>
/// <param name="Articles">The ordered list of article items to render inside the digest.</param>
/// <param name="UnsubscribeUrl">The signed link for unsubscribing from this newsletter.</param>
/// <param name="SettingsUrl">The link to the newsletter settings in the web frontend.</param>
public sealed record NewsletterRenderRequestDto(
    string? UserDisplayName,
    DateTime LocalTime,
    IReadOnlyList<NewsletterArticleItemDto> Articles,
    string UnsubscribeUrl,
    string SettingsUrl);

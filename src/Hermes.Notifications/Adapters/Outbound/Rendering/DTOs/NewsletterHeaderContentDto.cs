namespace Hermes.Notifications.Adapters.Outbound.Rendering.DTOs;

/// <summary>
/// Data transfer object for rendering newsletter HTML header content.
/// </summary>
public sealed record NewsletterHeaderContentDto(
    string Header,
    string Header2,
    string DateDisplay,
    string Intro);

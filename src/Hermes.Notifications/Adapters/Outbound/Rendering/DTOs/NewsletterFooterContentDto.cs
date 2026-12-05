namespace Hermes.Notifications.Adapters.Outbound.Rendering.DTOs;

/// <summary>
/// Data transfer object for rendering newsletter HTML footer content.
/// </summary>
public sealed record NewsletterFooterContentDto(
    string InfoFooter,
    string DeaboUrl,
    string SettingsUrl);

namespace Hermes.Notifications.Adapters.Outbound.Rendering.DTOs;

/// <summary>
/// The texts of the mail with a link for a new password.
/// </summary>
/// <param name="DateDisplay">The date in the header.</param>
/// <param name="ResetUrl">The link with the secret.</param>
/// <param name="ValidMinutes">How long the link works.</param>
/// <param name="SupportMail">The support address.</param>
/// <param name="InfoFooter">Says to which address the mail was sent.</param>
public sealed record PasswordResetContentDto(
    string DateDisplay,
    string ResetUrl,
    int ValidMinutes,
    string SupportMail,
    string InfoFooter);

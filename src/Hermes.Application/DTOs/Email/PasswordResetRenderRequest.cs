namespace Hermes.Application.DTOs.Email;

/// <summary>
/// Data needed by the renderer to produce the mail with a link for a new password. Like verification mails, it contains no
/// name, because the address may belong to somebody else (M31).
/// </summary>
/// <param name="LocalTime">The current time in the time zone of the newsletters, for the date in the e-mail.</param>
/// <param name="RecipientEmail">The recipient's e-mail address.</param>
/// <param name="ResetUrl">The link to the page for the new password. It contains the secret.</param>
/// <param name="ValidMinutes">How long the link works.</param>
/// <param name="SupportEmail">The support e-mail address to display in the e-mail footer.</param>
public sealed record PasswordResetRenderRequest(
    DateTime LocalTime,
    string RecipientEmail,
    string ResetUrl,
    int ValidMinutes,
    string SupportEmail);

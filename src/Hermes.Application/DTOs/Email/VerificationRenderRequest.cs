namespace Hermes.Application.DTOs.Email;

/// <summary>
/// Data needed by the renderer to produce a complete verification HTML body.
/// Defined in Application so the interface stays infrastructure-agnostic. It does not contain the name on purpose, because
/// anybody can register with the address of somebody else and could otherwise send them their own text with a link (M31).
/// </summary>
/// <param name="LocalTime">The current time in the time zone of the newsletters, for the date in the e-mail.</param>
/// <param name="RecipientEmail">The recipient's e-mail address.</param>
/// <param name="VerificationCode">The verification code to embed in the e-mail.</param>
/// <param name="SupportEmail">The support e-mail address to display in the e-mail footer.</param>
/// <param name="SettingsUrl">The link to the profile settings, where the user enters the code.</param>
public sealed record VerificationRenderRequest(
    DateTime LocalTime,
    string RecipientEmail,
    string VerificationCode,
    string SupportEmail,
    string SettingsUrl);

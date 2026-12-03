using System.Globalization;
using Hermes.Application.DTOs.Email;
using Hermes.Application.Ports.Outbound.Notifications;
using Hermes.Notifications.Adapters.Outbound.Rendering.Builders;
using Hermes.Notifications.Adapters.Outbound.Rendering.DTOs;

namespace Hermes.Notifications.Adapters.Outbound.Rendering.Services;

/// <summary>
/// Creates the mail with a link for a new password, in the style of the verification mail.
/// </summary>
public sealed class PasswordResetRenderer : IPasswordResetRenderer
{
    private static readonly CultureInfo _culture = CultureInfo.GetCultureInfo("de-DE");

    /// <inheritdoc />
    public EmailBodyDto Render(PasswordResetRenderRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);

        PasswordResetContentDto content = new(
            DateDisplay: request.LocalTime.ToString("dd. MMMM yyyy", _culture),
            ResetUrl: request.ResetUrl,
            ValidMinutes: request.ValidMinutes,
            SupportMail: request.SupportEmail,
            InfoFooter: $"Diese E-Mail wurde an {request.RecipientEmail} gesendet");

        return new EmailBodyDto(
            Html: PasswordResetMailHelper.BuildHtml(content),
            Text: PasswordResetMailHelper.BuildText(content));
    }
}

using System.Globalization;
using Hermes.Application.DTOs.Email;
using Hermes.Notifications.Adapters.Outbound.Rendering.Builders;
using Hermes.Notifications.Adapters.Outbound.Rendering.DTOs;
using Hermes.Application.Ports.Outbound.Notifications;

namespace Hermes.Notifications.Adapters.Outbound.Rendering.Services;

/// <summary>
/// Creates verification mails as HTML and plain text from the same contents.
/// </summary>
public sealed class VerificationRenderer : IVerificationRenderer
{
    private static readonly CultureInfo _culture = CultureInfo.GetCultureInfo("de-DE");

    /// <inheritdoc />
    public EmailBodyDto Render(VerificationRenderRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);

        string dateDisplay = request.LocalTime.ToString("dd. MMMM yyyy", _culture);

        const string INTRO2 =
            "gib diesen Code bei Hermes ein, um deine E-Mail-Adresse zu verifizieren:";

        string infoFooter = $"Diese E-Mail wurde an {request.RecipientEmail} gesendet";

        VerificationContentDto content = new(
            Header: "Hermes",
            Header2: "Konto-Verifizierung",
            DateDisplay: dateDisplay,
            Intro: "Hallo,",
            Intro2: INTRO2,
            VerificationCode: request.VerificationCode,
            SupportMail: request.SupportEmail,
            InfoFooter: infoFooter,
            SettingsUrl: request.SettingsUrl);

        return new EmailBodyDto(
            Html: VerificationHtmlHelper.Build(content),
            Text: VerificationTextHelper.Build(content));
    }
}

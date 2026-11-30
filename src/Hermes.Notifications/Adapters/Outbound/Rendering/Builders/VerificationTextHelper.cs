using Hermes.Notifications.Adapters.Outbound.Rendering.DTOs;

namespace Hermes.Notifications.Adapters.Outbound.Rendering.Builders;

/// <summary>
/// Creates the plain text of verification mails. It contains everything that the HTML version shows.
/// </summary>
internal static class VerificationTextHelper
{
    public static string Build(VerificationContentDto content) =>
        PlainText.Join(
        [
            [content.Header, content.Header2, content.DateDisplay],
            [content.Intro],
            [content.Intro2],
            [$"Dein Verifizierungscode: {content.VerificationCode}"],
            ["Dieser Code ist für die nächsten 15 Minuten gültig. Falls du mehrere Codes bekommen hast, gilt nur der neueste."],
            ["Falls du diese E-Mail nicht angefordert hast, kannst du sie ignorieren."],
            [PlainText.SEPARATOR],
            [$"Hast du Fragen? Schreib uns an {content.SupportMail}"],
            [content.InfoFooter, $"Einstellungen ändern: {content.SettingsUrl}"],
            ["© Hermes · Alle Rechte vorbehalten"],
        ]);
}

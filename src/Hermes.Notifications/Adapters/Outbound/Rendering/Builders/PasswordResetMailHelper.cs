using System.Globalization;
using Hermes.Notifications.Adapters.Outbound.Rendering.DTOs;

namespace Hermes.Notifications.Adapters.Outbound.Rendering.Builders;

/// <summary>
/// Builds the HTML and the plain text of the mail with a link for a new password.
/// </summary>
internal static class PasswordResetMailHelper
{
    private const string HEADER = "Hermes";
    private const string HEADER2 = "Neues Passwort";
    private const string INTRO = "Hallo,";
    private const string INTRO2 = "jemand hat ein neues Passwort für dein Hermes-Konto angefordert. Mit diesem Link legst du es fest:";

    private static readonly string _template = HtmlTemplate.Read("PasswordReset.html");

    public static string BuildHtml(PasswordResetContentDto content) =>
        HtmlTemplate.Fill(_template, new Dictionary<string, string?>
        {
            ["HEADER"] = HEADER,
            ["HEADER2"] = HEADER2,
            ["DATE"] = content.DateDisplay,
            ["INTRO"] = INTRO,
            ["INTRO2"] = INTRO2,
            ["RESET_URL"] = content.ResetUrl,
            ["VALID_MINUTES"] = content.ValidMinutes.ToString(CultureInfo.InvariantCulture),
            ["SUPPORTMAIL"] = content.SupportMail,
            ["INFOFOOTER"] = content.InfoFooter,
        });

    public static string BuildText(PasswordResetContentDto content) =>
        PlainText.Join(
        [
            [HEADER, HEADER2, content.DateDisplay],
            [INTRO],
            [INTRO2],
            ["Neues Passwort festlegen:", content.ResetUrl],
            [string.Create(CultureInfo.InvariantCulture,
                $"Der Link funktioniert {content.ValidMinutes} Minuten lang und nur einmal. Falls du mehrere Mails bekommen hast, gilt nur der Link aus der neuesten.")],
            ["Falls du kein neues Passwort angefordert hast, kannst du diese E-Mail ignorieren. Dein Passwort bleibt dann unverändert."],
            [PlainText.SEPARATOR],
            [$"Hast du Fragen? Schreib uns an {content.SupportMail}"],
            [content.InfoFooter],
            ["© Hermes · Alle Rechte vorbehalten"],
        ]);
}

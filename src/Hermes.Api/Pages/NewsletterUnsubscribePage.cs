using System.Net;

namespace Hermes.Api.Pages;

/// <summary>
/// Renders the HTML pages behind the unsubscribe link. Every inserted value is HTML-encoded.
/// </summary>
internal static class NewsletterUnsubscribePage
{
    /// <summary>
    /// Renders the page that asks for confirmation. Its form has no <c>action</c>, so it posts back to the same URL including the token.
    /// </summary>
    /// <param name="newsletterNumber">The newsletter number, as shown in the subject of the mail.</param>
    /// <param name="styleNonce">The nonce that allows the inline style block.</param>
    /// <returns>The complete HTML page.</returns>
    public static string RenderConfirmation(int newsletterNumber, string styleNonce) =>
        RenderLayout(
            $"Newsletter #{newsletterNumber} abbestellen?",
            """
            <p>Du bekommst dann keine E-Mails mehr zu diesem Newsletter. Deine Einstellungen bleiben gespeichert.</p>
            <form method="post">
                <button type="submit">Jetzt abbestellen</button>
            </form>
            """,
            styleNonce);

    /// <summary>
    /// Renders the page shown after unsubscribing.
    /// </summary>
    /// <param name="newsletterNumber">The newsletter number, as shown in the subject of the mail.</param>
    /// <param name="settingsUrl">The link to the newsletter settings.</param>
    /// <param name="styleNonce">The nonce that allows the inline style block.</param>
    /// <returns>The complete HTML page.</returns>
    public static string RenderSuccess(int newsletterNumber, string settingsUrl, string styleNonce) =>
        RenderLayout(
            $"Newsletter #{newsletterNumber} ist abbestellt",
            $"""
            <p>Du bekommst keine weiteren E-Mails zu diesem Newsletter. Andere Newsletter sind davon nicht betroffen.</p>
            <p><a href="{Encode(settingsUrl)}">Newsletter-Einstellungen öffnen</a></p>
            """,
            styleNonce);

    /// <summary>
    /// Renders the page for a missing, incomplete, or forged link, including other ways to unsubscribe.
    /// </summary>
    /// <param name="settingsUrl">The link to the newsletter settings.</param>
    /// <param name="supportEmail">The support address.</param>
    /// <param name="styleNonce">The nonce that allows the inline style block.</param>
    /// <returns>The complete HTML page.</returns>
    public static string RenderInvalidLink(string settingsUrl, string supportEmail, string styleNonce) =>
        RenderLayout(
            "Dieser Abmelde-Link ist ungültig",
            $"""
            <p>Öffne den Link direkt aus der E-Mail, vielleicht wurde er beim Kopieren abgeschnitten.</p>
            <p>Du kannst den Newsletter auch in den <a href="{Encode(settingsUrl)}">Newsletter-Einstellungen</a> ausschalten
            oder uns schreiben: <a href="mailto:{Encode(supportEmail)}">{Encode(supportEmail)}</a></p>
            """,
            styleNonce);

    private static string RenderLayout(string heading, string contentHtml, string styleNonce) =>
        $$"""
        <!DOCTYPE html>
        <html lang="de">
        <head>
            <meta charset="utf-8">
            <meta name="viewport" content="width=device-width, initial-scale=1">
            <meta name="robots" content="noindex">
            <meta name="color-scheme" content="light dark">
            <title>{{Encode(heading)}} – Hermes</title>
            <style nonce="{{Encode(styleNonce)}}">
                :root { color-scheme: light dark; --text: #111; --background: #fff; --accent: #b00000; --on-accent: #fff; }
                @media (prefers-color-scheme: dark) { :root { --text: #f4f4f5; --background: #16161c; --accent: #ff8a80; --on-accent: #16161c; } }
                body { margin: 0; padding: 48px 24px; background: var(--background); color: var(--text); font: 18px/1.6 system-ui, sans-serif; }
                main { max-width: 560px; margin: 0 auto; }
                .brand { margin: 0 0 48px; font-size: 14px; font-weight: 700; letter-spacing: .2em; }
                h1 { margin: 0 0 16px; font-size: 32px; line-height: 1.2; overflow-wrap: break-word; }
                a { color: var(--accent); }
                button { margin-top: 16px; padding: 12px 24px; border: 0; background: var(--accent); color: var(--on-accent); font: inherit; font-weight: 700; cursor: pointer; }
                a:focus-visible, button:focus-visible { outline: 3px solid var(--text); outline-offset: 3px; }
            </style>
        </head>
        <body>
            <main>
                <p class="brand">HERMES</p>
                <h1>{{Encode(heading)}}</h1>
                {{contentHtml}}
            </main>
        </body>
        </html>
        """;

    private static string Encode(string value) => WebUtility.HtmlEncode(value);
}

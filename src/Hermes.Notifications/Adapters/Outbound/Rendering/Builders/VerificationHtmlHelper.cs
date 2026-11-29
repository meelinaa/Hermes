using System.Reflection;
using Hermes.Notifications.Adapters.Outbound.Rendering.DTOs;
using Hermes.Notifications.Adapters.Outbound.Rendering.Providers;

namespace Hermes.Notifications.Adapters.Outbound.Rendering.Builders;

/// <summary>
/// Internal builder class for assembling account verification HTML emails.
/// </summary>
public class VerificationHtmlHelper
{
    /// <summary>
    /// Assembles verification HTML content by substituting DTO values into the embedded Verification.html template.
    /// </summary>
    /// <param name="verificationContent">The verification content DTO.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The complete rendered verification HTML string.</returns>
    public static async Task<string> BuildAsync(
        VerificationContentDto verificationContent,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(verificationContent);

        Assembly assembly = typeof(VerificationHtmlHelper).Assembly;

        string verificationTpl = await EmbeddedTemplateProvider.ReadEmbeddedTemplateAsync(assembly, "Verification.html", cancellationToken).ConfigureAwait(false);

        return HtmlTemplate.Fill(verificationTpl, new Dictionary<string, string?>
        {
            ["HEADER"] = verificationContent.Header,
            ["HEADER2"] = verificationContent.Header2,
            ["DATE"] = verificationContent.DateDisplay,
            ["INTRO"] = verificationContent.Intro,
            ["INTRO2"] = verificationContent.Intro2,
            ["VERIFICATION_CODE"] = verificationContent.VerificationCode,
            ["SUPPORTMAIL"] = verificationContent.SupportMail,
            ["INFOFOOTER"] = verificationContent.InfoFooter,
            ["SETTINGSFOOTER"] = verificationContent.SettingsUrl,
        });
    }
}

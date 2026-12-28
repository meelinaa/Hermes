namespace Hermes.Notifications.Adapters.Outbound.Rendering.Builders;

/// <summary>
/// Creates the HTML of verification mails.
/// </summary>
internal static class VerificationHtmlHelper
{
    private static readonly string _template = HtmlTemplate.Read("Verification.html");

    /// <summary>
    /// Assembles verification HTML content by substituting DTO values into the embedded Verification.html template.
    /// </summary>
    /// <param name="verificationContent">The verification content DTO.</param>
    /// <returns>The complete rendered verification HTML string.</returns>
    public static string Build(VerificationContentDto verificationContent) =>
        HtmlTemplate.Fill(_template, new Dictionary<string, string?>
        {
            ["HEADER"] = verificationContent.Header,
            ["HEADER2"] = verificationContent.Header2,
            ["DATE"] = verificationContent.DateDisplay,
            ["INTRO"] = verificationContent.Intro,
            ["INTRO2"] = verificationContent.Intro2,
            ["VERIFICATION_CODE"] = verificationContent.VerificationCode,
            ["VALIDITY_MINUTES"] = VerificationCodes.VALIDITY_MINUTES.ToString(CultureInfo.InvariantCulture),
            ["SUPPORTMAIL"] = verificationContent.SupportMail,
            ["INFOFOOTER"] = verificationContent.InfoFooter,
            ["SETTINGSFOOTER"] = verificationContent.SettingsUrl,
        });
}

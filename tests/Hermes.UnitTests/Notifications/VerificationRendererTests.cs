using Hermes.Application.DTOs.Email;
using Hermes.Notifications.Adapters.Outbound.Rendering.Services;
using Xunit;

namespace Hermes.UnitTests.Notifications;

/// <summary>
/// Contains unit tests for <see cref="VerificationRenderer"/>,
/// verifying verification code placement, date formatting, and HTML encoding.
/// </summary>
public sealed class VerificationRendererTests
{
    private static readonly DateTime _localTime = new(2026, 8, 16, 0, 30, 0);

    /// <summary>
    /// Tests that <see cref="VerificationRenderer.Render"/> throws <see cref="ArgumentNullException"/>
    /// when the request argument is null.
    /// </summary>
    [Fact]
    public void Render_Should_ThrowArgumentNullException_WhenRequestIsNull()
    {
        // Arrange
        VerificationRenderer sut = new();

        // Act & Assert
        Assert.Throws<ArgumentNullException>(() => sut.Render(null!));
    }

    /// <summary>
    /// Tests that the verification email renders the 6-digit code, the German date, and a greeting.
    /// </summary>
    [Fact]
    public void Render_Should_RenderTemplateWithCode()
    {
        // Arrange
        VerificationRenderer sut = new();

        VerificationRenderRequest request = new(
            LocalTime: _localTime,
            RecipientEmail: "max@example.org",
            VerificationCode: "481516",
            SupportEmail: "support@hermes.de",
            SettingsUrl: "https://hermes.de/user-settings");

        // Act
        string html = sut.Render(request).Html;

        // Assert
        Assert.Contains("Hallo,", html);
        Assert.Contains("16. August 2026", html);
        Assert.Contains("481516", html);
        Assert.Contains("gilt nur der neueste", html);
        Assert.Contains("support@hermes.de", html);
        Assert.Contains("max@example.org", html);
        Assert.Contains("<a href=\"https://hermes.de/user-settings\"", html);
        Assert.DoesNotContain("Abmelden", html);
        Assert.DoesNotContain("{{", html);

        // Nothing is loaded from other websites, e.g. fonts from Google (L32)
        Assert.DoesNotMatch("(?i)src=|@import|url\\(|<link|<script|<iframe|background=", html);
    }

    /// <summary>
    /// Tests the whole plain text. Nothing is encoded like HTML.
    /// </summary>
    [Fact]
    public void Render_Should_CreatePlainText()
    {
        // Arrange
        VerificationRenderRequest request = new(
            LocalTime: _localTime,
            RecipientEmail: "max&erika@example.org",
            VerificationCode: "481516",
            SupportEmail: "support@hermes.de",
            SettingsUrl: "https://hermes.de/user-settings");

        // Act
        string text = new VerificationRenderer().Render(request).Text;

        // Assert
        Assert.Equal(
            """
            Hermes
            Konto-Verifizierung
            16. August 2026

            Hallo,

            gib diesen Code bei Hermes ein, um deine E-Mail-Adresse zu verifizieren:

            Dein Verifizierungscode: 481516

            Dieser Code ist für die nächsten 15 Minuten gültig. Falls du mehrere Codes bekommen hast, gilt nur der neueste.

            Falls du diese E-Mail nicht angefordert hast, kannst du sie ignorieren.

            ----------------------------------------

            Hast du Fragen? Schreib uns an support@hermes.de

            Diese E-Mail wurde an max&erika@example.org gesendet
            Einstellungen ändern: https://hermes.de/user-settings

            © Hermes · Alle Rechte vorbehalten

            """.ReplaceLineEndings("\r\n"),
            text);
    }

    /// <summary>
    /// Tests that placeholders in the address stay normal text (L24). The code is only shown once.
    /// </summary>
    [Fact]
    public void Render_Should_NotFillPlaceholdersInContents()
    {
        // Arrange
        VerificationRenderer sut = new();
        VerificationRenderRequest request = new(
            LocalTime: _localTime,
            RecipientEmail: "{{VERIFICATION_CODE}}@example.org",
            VerificationCode: "481516",
            SupportEmail: "support@hermes.de",
            SettingsUrl: "https://hermes.de/user-settings");

        // Act
        string html = sut.Render(request).Html;

        // Assert
        Assert.Contains("an {{VERIFICATION_CODE}}@example.org gesendet", html);
        Assert.Equal(2, html.Split("481516").Length);
    }

    /// <summary>
    /// Tests that HTML characters in the values are encoded.
    /// </summary>
    [Fact]
    public void Render_Should_HtmlEncodeUserValues()
    {
        // Arrange
        VerificationRenderer sut = new();

        VerificationRenderRequest request = new(
            LocalTime: _localTime,
            RecipientEmail: "<b>user&test</b>@example.org",
            VerificationCode: "999999",
            SupportEmail: "support@hermes.de",
            SettingsUrl: "https://hermes.de/user-settings?a=1&b=2");

        // Act
        string html = sut.Render(request).Html;

        // Assert
        Assert.Contains("&lt;b&gt;user&amp;test&lt;/b&gt;@example.org", html);
        Assert.Contains("https://hermes.de/user-settings?a=1&amp;b=2", html);
    }
}

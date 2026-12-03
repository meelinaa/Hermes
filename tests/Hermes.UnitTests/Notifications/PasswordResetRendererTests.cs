using Hermes.Application.DTOs.Email;
using Hermes.Notifications.Adapters.Outbound.Rendering.Services;
using Xunit;

namespace Hermes.UnitTests.Notifications;

/// <summary>
/// The mail with a link for a new password (<see cref="PasswordResetRenderer"/>).
/// </summary>
public sealed class PasswordResetRendererTests
{
    private static readonly PasswordResetRenderRequest Request = new(
        LocalTime: new DateTime(2026, 12, 3, 13, 0, 0),
        RecipientEmail: "max@example.org",
        ResetUrl: "https://hermes.de/reset-password#user=42&token=AbC-_1",
        ValidMinutes: 60,
        SupportEmail: "support@hermes.de");

    [Fact]
    public void Render_Should_ThrowArgumentNullException_WhenRequestIsNull() =>
        Assert.Throws<ArgumentNullException>(() => new PasswordResetRenderer().Render(null!));

    [Fact]
    public void Render_Should_ContainLinkAndRules()
    {
        // Act
        EmailBodyDto mail = new PasswordResetRenderer().Render(Request);

        // Assert
        Assert.Contains("03. Dezember 2026", mail.Html);
        Assert.Equal(3, mail.Html.Split("https://hermes.de/reset-password#user=42&amp;token=AbC-_1").Length - 1);
        Assert.Contains("<strong>60 Minuten</strong>", mail.Html);
        Assert.Contains("Dein Passwort bleibt dann unverändert.", mail.Html);
        Assert.Contains("max@example.org", mail.Html);
        Assert.Contains("support@hermes.de", mail.Html);
        Assert.DoesNotContain("{{", mail.Html);
        Assert.Contains("https://hermes.de/reset-password#user=42&token=AbC-_1", mail.Text);

        // Nothing is loaded from other websites (L32), and there is no name (M31).
        Assert.DoesNotMatch(@"(?i)src=|@import|url\(|<link|<script|<iframe|background=", mail.Html);
        Assert.DoesNotContain("Hallo Max", mail.Html);
    }
}

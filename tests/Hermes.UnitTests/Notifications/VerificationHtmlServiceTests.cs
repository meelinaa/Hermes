using Hermes.Application.DTOs.Email;
using Hermes.Notifications.Adapters.Outbound.Rendering.Services;
using Xunit;

namespace Hermes.UnitTests.Notifications;

/// <summary>
/// Contains unit tests for <see cref="VerificationHtmlService"/> and <see cref="VerificationHtmlHelper"/>,
/// verifying verification code placement, date formatting, and HTML encoding.
/// </summary>
public sealed class VerificationHtmlServiceTests
{
    private static readonly DateTime _localTime = new(2026, 8, 16, 0, 30, 0);

    /// <summary>
    /// Tests that <see cref="VerificationHtmlService.RenderVerificationAsync"/> throws <see cref="ArgumentNullException"/>
    /// when the request argument is null.
    /// </summary>
    [Fact]
    public async Task RenderVerificationAsync_Should_ThrowArgumentNullException_WhenRequestIsNull()
    {
        // Arrange
        VerificationHtmlService sut = new();

        // Act & Assert
        await Assert.ThrowsAsync<ArgumentNullException>(() => sut.RenderVerificationAsync(null!));
    }

    /// <summary>
    /// Tests that the verification email renders the 6-digit code, the German date, and a greeting.
    /// </summary>
    [Fact]
    public async Task RenderVerificationAsync_Should_RenderTemplateWithCode()
    {
        // Arrange
        VerificationHtmlService sut = new();

        VerificationRenderRequest request = new(
            LocalTime: _localTime,
            RecipientEmail: "max@example.org",
            VerificationCode: "481516",
            SupportEmail: "support@hermes.de",
            SettingsUrl: "https://hermes.de/user-settings");

        // Act
        string html = await sut.RenderVerificationAsync(request);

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
    /// Tests that placeholders in the address stay normal text (L24). The code is only shown once.
    /// </summary>
    [Fact]
    public async Task RenderVerificationAsync_Should_NotFillPlaceholdersInContents()
    {
        // Arrange
        VerificationHtmlService sut = new();
        VerificationRenderRequest request = new(
            LocalTime: _localTime,
            RecipientEmail: "{{VERIFICATION_CODE}}@example.org",
            VerificationCode: "481516",
            SupportEmail: "support@hermes.de",
            SettingsUrl: "https://hermes.de/user-settings");

        // Act
        string html = await sut.RenderVerificationAsync(request);

        // Assert
        Assert.Contains("an {{VERIFICATION_CODE}}@example.org gesendet", html);
        Assert.Equal(2, html.Split("481516").Length);
    }

    /// <summary>
    /// Tests that HTML characters in the values are encoded.
    /// </summary>
    [Fact]
    public async Task RenderVerificationAsync_Should_HtmlEncodeUserValues()
    {
        // Arrange
        VerificationHtmlService sut = new();

        VerificationRenderRequest request = new(
            LocalTime: _localTime,
            RecipientEmail: "<b>user&test</b>@example.org",
            VerificationCode: "999999",
            SupportEmail: "support@hermes.de",
            SettingsUrl: "https://hermes.de/user-settings?a=1&b=2");

        // Act
        string html = await sut.RenderVerificationAsync(request);

        // Assert
        Assert.Contains("&lt;b&gt;user&amp;test&lt;/b&gt;@example.org", html);
        Assert.Contains("https://hermes.de/user-settings?a=1&amp;b=2", html);
    }
}

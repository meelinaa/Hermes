using System.Text.RegularExpressions;
using Hermes.Application.DTOs.Email;
using Hermes.Notifications.Adapters.Outbound.Rendering.Services;
using Microsoft.Extensions.Time.Testing;
using Xunit;

namespace Hermes.UnitTests.Notifications;

/// <summary>
/// Contains unit tests for <see cref="NewsletterHtmlService"/> and <see cref="NewsletterHtmlHelper"/>,
/// verifying time-of-day greetings, user display name formatting, HTML escaping, and embedded template rendering.
/// </summary>
public sealed class NewsletterHtmlServiceTests
{
    private const string UNSUBSCRIBE_URL = "https://api.hermes.test/unsubscribe?token=abc";
    private const string SETTINGS_URL = "https://hermes.test/news-settings";

    /// <summary>
    /// Tests that <see cref="NewsletterHtmlService.RenderNewsletterAsync"/> throws <see cref="ArgumentNullException"/>
    /// when the request is null.
    /// </summary>
    [Fact]
    public async Task RenderNewsletterAsync_Should_ThrowArgumentNullException_WhenRequestIsNull()
    {
        // Arrange
        NewsletterHtmlService sut = new(TimeProvider.System);

        // Act & Assert
        await Assert.ThrowsAsync<ArgumentNullException>(() => sut.RenderNewsletterAsync(null!));
    }

    /// <summary>
    /// Tests time-of-day greeting branches based on the hour of the day (Morning < 12, Afternoon < 18, Evening >= 18).
    /// </summary>
    [Theory]
    [InlineData(8, "Guten Morgen")]
    [InlineData(14, "Guten Tag")]
    [InlineData(20, "Guten Abend")]
    public async Task RenderNewsletterAsync_Should_SelectCorrectGreeting_BasedOnTimeOfDay(int hour, string expectedGreeting)
    {
        // Arrange
        DateTime fixedInstant = new(2026, 8, 17, hour, 0, 0, DateTimeKind.Utc);
        FakeTimeProvider timeProvider = new(fixedInstant);
        NewsletterHtmlService sut = new(timeProvider);

        NewsletterRenderRequestDto request = new(
            UserDisplayName: "Erika",
            Articles: [
                new NewsletterArticleItemDto("Tech", "Title 1", "Content 1", "https://news/1", "https://img/1")
            ],
            UnsubscribeUrl: UNSUBSCRIBE_URL,
            SettingsUrl: SETTINGS_URL);

        // Act
        string html = await sut.RenderNewsletterAsync(request);

        // Assert
        Assert.Contains($"{expectedGreeting}, Erika!", html);
    }

    /// <summary>
    /// Tests that when <see cref="NewsletterRenderRequestDto.UserDisplayName"/> is null or whitespace,
    /// the greeting omits the name segment.
    /// </summary>
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public async Task RenderNewsletterAsync_Should_OmitNameInGreeting_WhenDisplayNameBlank(string? blankName)
    {
        // Arrange
        DateTime fixedInstant = new(2026, 8, 17, 9, 0, 0, DateTimeKind.Utc);
        FakeTimeProvider timeProvider = new(fixedInstant);
        NewsletterHtmlService sut = new(timeProvider);

        NewsletterRenderRequestDto request = new(
            UserDisplayName: blankName,
            Articles: [
                new NewsletterArticleItemDto("Tech", "Title 1", "Content 1", "https://news/1", "https://img/1")
            ],
            UnsubscribeUrl: UNSUBSCRIBE_URL,
            SettingsUrl: SETTINGS_URL);

        // Act
        string html = await sut.RenderNewsletterAsync(request);

        // Assert
        Assert.Contains("Guten Morgen! Hier sind die wichtigsten Nachrichten.", html);
    }

    /// <summary>
    /// Tests that HTML special characters (e.g. &lt;, &gt;, &amp;, &quot;) in article fields and headers are properly HTML-encoded.
    /// </summary>
    [Fact]
    public async Task RenderNewsletterAsync_Should_HtmlEncodeArticleFields()
    {
        // Arrange
        NewsletterHtmlService sut = new(TimeProvider.System);
        NewsletterRenderRequestDto request = new(
            UserDisplayName: "<Admin & Tester>",
            Articles: [
                new NewsletterArticleItemDto("Tech & Science", "<b>Bold Title</b>", "Description with \"quotes\" & <tags>", "https://news?a=1&b=2", "https://img?x=1&y=2")
            ],
            UnsubscribeUrl: UNSUBSCRIBE_URL,
            SettingsUrl: SETTINGS_URL);

        // Act
        string html = await sut.RenderNewsletterAsync(request);

        // Assert
        Assert.Contains("&lt;Admin &amp; Tester&gt;", html);
        Assert.Contains("Tech &amp; Science", html);
        Assert.Contains("&lt;b&gt;Bold Title&lt;/b&gt;", html);
        Assert.Contains("Description with &quot;quotes&quot; &amp; &lt;tags&gt;", html);
    }

    /// <summary>
    /// Tests that the footer links lead to the unsubscribe and settings pages (M15). Previously both were <c>#</c>.
    /// </summary>
    [Fact]
    public async Task RenderNewsletterAsync_Should_LinkToUnsubscribeAndSettingsPages()
    {
        // Arrange
        NewsletterHtmlService sut = new(TimeProvider.System);
        NewsletterRenderRequestDto request = new(
            "Erika",
            [new NewsletterArticleItemDto("Tech", "Title", "Content", "https://news/1", "https://img/1")],
            UnsubscribeUrl: "https://api.hermes.test/unsubscribe?token=abc&x=\"1\"",
            SettingsUrl: SETTINGS_URL);

        // Act
        string html = await sut.RenderNewsletterAsync(request);

        // Assert
        Assert.Contains("<a href=\"https://api.hermes.test/unsubscribe?token=abc&amp;x=&quot;1&quot;\"", html);
        Assert.Contains($"<a href=\"{SETTINGS_URL}\"", html);
        Assert.DoesNotContain("href=\"#\"", html);
    }

    /// <summary>
    /// Tests that an article without an image or a link does not get an empty one, e.g. in demo mode (M24).
    /// </summary>
    [Fact]
    public async Task RenderNewsletterAsync_Should_LeaveOutMissingImageAndLink()
    {
        // Arrange
        NewsletterHtmlService sut = new(TimeProvider.System);
        NewsletterRenderRequestDto request = new(
            "Erika",
            [
                new NewsletterArticleItemDto("Demo", "Title without both", "Content", Url: "", ImageUrl: ""),
                new NewsletterArticleItemDto("Tech", "Title with both", "Content", "https://news/1", "https://img/1")
            ],
            UNSUBSCRIBE_URL,
            SETTINGS_URL);

        // Act
        string html = await sut.RenderNewsletterAsync(request);

        // Assert
        Assert.Contains("Title without both", html);
        Match image = Assert.Single(Regex.Matches(html, "<img src=\"(.*?)\" alt=\"(.*?)\""));
        Assert.Equal(("https://img/1", "Title with both"), (image.Groups[1].Value, image.Groups[2].Value));
        Assert.Equal("https://news/1", Assert.Single(Regex.Matches(html, "<a href=\"([^\"]*)\"[^>]*>Weiterlesen")).Groups[1].Value);
        Assert.DoesNotContain("{{", html);
    }

    /// <summary>
    /// Tests that <see cref="NewsletterHtmlService.RenderNewsletterAsync"/> respects the cancellation token.
    /// </summary>
    [Fact]
    public async Task RenderNewsletterAsync_Should_RespectCancellationToken()
    {
        // Arrange
        NewsletterHtmlService sut = new(TimeProvider.System);
        NewsletterRenderRequestDto request = new("User", [new("Cat", "Tit", "Con", "Url", "Img")], UNSUBSCRIBE_URL, SETTINGS_URL);
        using CancellationTokenSource cts = new();
        cts.Cancel();

        // Act & Assert
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => sut.RenderNewsletterAsync(request, cts.Token));
    }
}

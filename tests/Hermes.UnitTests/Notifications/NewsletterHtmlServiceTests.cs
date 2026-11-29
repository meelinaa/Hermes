using System.Text.RegularExpressions;
using Hermes.Application.DTOs.Email;
using Hermes.Notifications.Adapters.Outbound.Rendering.Services;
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

    private static readonly DateTime _localTime = new(2026, 8, 17, 9, 0, 0);

    /// <summary>
    /// Tests that <see cref="NewsletterHtmlService.RenderNewsletterAsync"/> throws <see cref="ArgumentNullException"/>
    /// when the request is null.
    /// </summary>
    [Fact]
    public async Task RenderNewsletterAsync_Should_ThrowArgumentNullException_WhenRequestIsNull()
    {
        // Arrange
        NewsletterHtmlService sut = new();

        // Act & Assert
        await Assert.ThrowsAsync<ArgumentNullException>(() => sut.RenderNewsletterAsync(null!));
    }

    /// <summary>
    /// Tests that the date and the greeting use the given local time: morning until 12:00, then day until 18:00, then
    /// evening.
    /// </summary>
    [Theory]
    [InlineData(0, "Guten Morgen")]
    [InlineData(11, "Guten Morgen")]
    [InlineData(12, "Guten Tag")]
    [InlineData(17, "Guten Tag")]
    [InlineData(18, "Guten Abend")]
    public async Task RenderNewsletterAsync_Should_SelectCorrectGreeting_BasedOnTimeOfDay(int hour, string expectedGreeting)
    {
        // Arrange
        NewsletterHtmlService sut = new();

        NewsletterRenderRequestDto request = new(
            UserDisplayName: "Erika",
            LocalTime: new DateTime(2026, 8, 17, hour, 59, 0),
            Articles: [
                new NewsletterArticleItemDto("Tech", "Title 1", "Content 1", "https://news/1", "https://img/1")
            ],
            UnsubscribeUrl: UNSUBSCRIBE_URL,
            SettingsUrl: SETTINGS_URL);

        // Act
        string html = await sut.RenderNewsletterAsync(request);

        // Assert
        Assert.Contains($"{expectedGreeting}, Erika!", html);
        Assert.Contains("Montag, 17. August 2026", html);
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
        NewsletterHtmlService sut = new();

        NewsletterRenderRequestDto request = new(
            UserDisplayName: blankName,
            LocalTime: _localTime,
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
        NewsletterHtmlService sut = new();
        NewsletterRenderRequestDto request = new(
            UserDisplayName: "<Admin & Tester>",
            LocalTime: _localTime,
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
        NewsletterHtmlService sut = new();
        NewsletterRenderRequestDto request = new(
            "Erika",
            _localTime,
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
        NewsletterHtmlService sut = new();
        NewsletterRenderRequestDto request = new(
            "Erika",
            _localTime,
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
    /// Tests that placeholders in an article or name, such as "{{URL}}", stay normal text (L24). Otherwise an article could
    /// show contents from other fields.
    /// </summary>
    [Fact]
    public async Task RenderNewsletterAsync_Should_NotFillPlaceholdersInContents()
    {
        // Arrange
        NewsletterHtmlService sut = new();
        NewsletterRenderRequestDto request = new(
            "{{DATE}} {{LINK}}",
            _localTime,
            [new NewsletterArticleItemDto("{{TITLE}}", "{{CONTENT}} {{IMAGE}}", "{{URL}} {{IMAGEURL}}", "https://news/1", "https://img/1")],
            "https://hermes.test/unsubscribe?token={{SETTINGSFOOTER}}",
            SETTINGS_URL);

        // Act
        string html = await sut.RenderNewsletterAsync(request);

        // Assert
        Assert.Contains("Guten Morgen, {{DATE}} {{LINK}}!", html);
        Assert.Contains(">{{TITLE}}</span>", html);
        Assert.Equal("{{CONTENT}} {{IMAGE}}", Regex.Match(html, "<h2[^>]*>\\s*(.*?)\\s*</h2>").Groups[1].Value);
        Assert.Contains(" {{URL}} {{IMAGEURL}}", html);
        Assert.Contains("<img src=\"https://img/1\" alt=\"{{CONTENT}} {{IMAGE}}\"", html);
        Assert.Contains("<a href=\"https://hermes.test/unsubscribe?token={{SETTINGSFOOTER}}\"", html);
    }

    /// <summary>
    /// Tests that the mail loads nothing except the images of its articles (L32). Fonts from Google would show Google the IP
    /// address of the recipient and when the mail is read.
    /// </summary>
    [Fact]
    public async Task RenderNewsletterAsync_Should_OnlyLoadArticleImages()
    {
        NewsletterRenderRequestDto request = new(
            "Erika", _localTime, [new("Tech", "Title", "Content", "https://news/1", "https://img/1")], UNSUBSCRIBE_URL, SETTINGS_URL);

        string html = await new NewsletterHtmlService().RenderNewsletterAsync(request);

        Assert.Equal(["https://img/1"], Regex.Matches(html, "src=\"(.*?)\"").Select(match => match.Groups[1].Value));
        Assert.DoesNotMatch("(?i)@import|url\\(|<link|<script|<iframe|background=", html);
    }

    /// <summary>
    /// Tests that <see cref="NewsletterHtmlService.RenderNewsletterAsync"/> respects the cancellation token.
    /// </summary>
    [Fact]
    public async Task RenderNewsletterAsync_Should_RespectCancellationToken()
    {
        // Arrange
        NewsletterHtmlService sut = new();
        NewsletterRenderRequestDto request = new("User", _localTime, [new("Cat", "Tit", "Con", "Url", "Img")], UNSUBSCRIBE_URL, SETTINGS_URL);
        using CancellationTokenSource cts = new();
        cts.Cancel();

        // Act & Assert
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => sut.RenderNewsletterAsync(request, cts.Token));
    }
}

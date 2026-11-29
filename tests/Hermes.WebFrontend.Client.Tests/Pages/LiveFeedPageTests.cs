using System.Net;
using System.Text;
using AngleSharp.Dom;
using Blazored.LocalStorage;
using Bunit;
using Hermes.WebFrontend.Client.Pages;
using Hermes.WebFrontend.Client.Services.Api;
using Hermes.WebFrontend.Client.Services.Auth;
using Hermes.WebFrontend.Client.Services.Notifications;
using Hermes.WebFrontend.Client.ViewModels;
using Microsoft.Extensions.DependencyInjection;
using Moq;
using Xunit;

namespace Hermes.WebFrontend.Client.Tests.Pages;

/// <summary>
/// bUnit tests verifying how <see cref="LiveFeedPage"/> shows real and made-up articles (M24). Only the answer of the API
/// is replaced, so the tests also cover reading it.
/// </summary>
public sealed class LiveFeedPageTests : BunitContext
{
    private const string REAL_ARTICLE =
        """{ "title": "Echte Nachricht", "category": ["technology"], "link": "https://news.example.com/1", "isDemo": false }""";

    private const string DEMO_ARTICLE =
        """{ "title": "Demo: Neues", "category": ["technology"], "link": null, "isDemo": true }""";

    private int _requestCount;

    /// <summary>Answers each search with the given articles.</summary>
    private sealed class FakeApi(LiveFeedPageTests test, string articles) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            test._requestCount++;
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent($"[{articles}]", Encoding.UTF8, "application/json")
            });
        }
    }

    private IRenderedComponent<LiveFeedPage> RenderPage(string articles)
    {
        HttpClient httpClient = new(new FakeApi(this, articles)) { BaseAddress = new Uri("http://localhost:5165/") };
        Services.AddSingleton(new LiveFeedViewModel(
            new NewsFeedApiClient(httpClient),
            httpClient,
            new AuthTokenStore(Mock.Of<ILocalStorageService>()),
            Mock.Of<IToastNotificationService>()));
        return Render<LiveFeedPage>();
    }

    private static async Task<IReadOnlyList<IElement>> SearchAsync(IRenderedComponent<LiveFeedPage> page)
    {
        await page.Find(".live-feed-btn-search").ClickAsync();
        page.WaitForAssertion(() => Assert.False(page.Find(".live-feed-btn-search").HasAttribute("disabled")));
        return page.FindAll("article.live-feed-article-card");
    }

    /// <summary>
    /// Tests that made-up articles have a notice above them and a badge but no links, even next to real articles.
    /// </summary>
    [Fact]
    public async Task Page_Should_MarkMadeUpArticles()
    {
        // Arrange
        IRenderedComponent<LiveFeedPage> page = RenderPage($"{DEMO_ARTICLE}, {REAL_ARTICLE}");

        // Act
        IReadOnlyList<IElement> cards = await SearchAsync(page);

        // Assert
        Assert.Contains("Diese Artikel sind erfunden", page.Find(".live-feed-demo-notice").TextContent);
        Assert.Equal("Demo", cards[0].QuerySelector(".live-feed-demo-badge")?.TextContent);
        Assert.Equal("Demo: Neues", cards[0].QuerySelector("h2")?.TextContent.Trim());
        Assert.Empty(cards[0].QuerySelectorAll("a"));

        Assert.Null(cards[1].QuerySelector(".live-feed-demo-badge"));
        Assert.Equal(["Echte Nachricht", "Originalartikel lesen ↗"], cards[1].QuerySelectorAll("a").Select(link => link.TextContent.Trim()));
        Assert.All(cards[1].QuerySelectorAll("a"), link => Assert.Equal("https://news.example.com/1", link.GetAttribute("href")));
    }

    /// <summary>
    /// Tests that real articles are not marked.
    /// </summary>
    [Fact]
    public async Task Page_Should_NotMarkRealArticles()
    {
        // Arrange
        IRenderedComponent<LiveFeedPage> page = RenderPage(REAL_ARTICLE);

        // Act
        Assert.Single(await SearchAsync(page));

        // Assert
        Assert.Empty(page.FindAll(".live-feed-demo-notice"));
        Assert.Empty(page.FindAll(".live-feed-demo-badge"));
    }

    /// <summary>
    /// Tests that resetting the filters shows the start view again without another search. A search without filters would
    /// only return an error.
    /// </summary>
    [Fact]
    public async Task ClearButton_Should_ShowStartViewWithoutSearching()
    {
        // Arrange
        IRenderedComponent<LiveFeedPage> page = RenderPage(REAL_ARTICLE);
        page.Find("input[type=search]").Input("energie");
        Assert.Single(await SearchAsync(page));

        // Act
        await page.Find(".live-feed-btn-clear").ClickAsync();

        // Assert
        Assert.Empty(page.FindAll("article.live-feed-article-card"));
        Assert.Equal("Bereit für deine Suche", page.Find(".live-feed-empty-title").TextContent);
        Assert.Equal(string.Empty, page.Find("input[type=search]").GetAttribute("value") ?? string.Empty);
        Assert.Equal(1, _requestCount);
    }
}

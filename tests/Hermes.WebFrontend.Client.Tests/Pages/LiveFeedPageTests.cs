namespace Hermes.WebFrontend.Client.Tests.Pages;

/// <summary>
/// bUnit tests verifying how <see cref="LiveFeedPage"/> shows real and made-up articles (M24). Only the answer of the API
/// is replaced, so the tests also cover reading it.
/// </summary>
public sealed class LiveFeedPageTests : BunitContext
{
    private const string REAL_ARTICLE =
        """
        { "title": "Echte Nachricht", "category": ["Science"], "link": "https://news.example.com/1", "isDemo": false,
          "imageUrl": "https://news.example.com/1.jpg" }
        """;

    private const string ARTICLE_WITHOUT_IMAGE =
        """{ "title": "Ohne Bild", "category": ["Focus"], "link": "https://news.example.com/2", "isDemo": false }""";

    private const string DEMO_ARTICLE =
        """{ "title": "Demo: Neues", "category": ["technology"], "link": null, "isDemo": true }""";

    private readonly FakeWebsite _api = new();

    private IRenderedComponent<LiveFeedPage> RenderPage(string articles)
    {
        _api.Answer($"[{articles}]");
        Services.AddSingleton(new LiveFeedViewModel(
            new NewsFeedApiClient(_api.Api),
            new NewsSubscriptionApiClient(_api.Api),
            new FakeWebsite().Session,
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
    /// Tests that made-up articles have a notice above them and a badge but no links, even next to real articles. Their
    /// categories are German (A11Y-9). Real articles have the name of their source instead, e.g. of the journal Science. Screen
    /// readers skip the image, because the title follows.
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
        Assert.Equal("Demo: Neues", cards[0].QuerySelector("h3")?.TextContent.Trim());
        Assert.Equal("Technologie", cards[0].QuerySelector(".live-feed-category-tag")?.TextContent);
        Assert.Empty(cards[0].QuerySelectorAll("a"));

        Assert.Null(cards[1].QuerySelector(".live-feed-demo-badge"));
        Assert.Equal("Science", cards[1].QuerySelector(".live-feed-category-tag")?.TextContent);
        Assert.Equal("", cards[1].QuerySelector("img")?.GetAttribute("alt"));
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
    /// Tests that real articles without an image get a drawing instead, so all cards look alike. Made-up articles never have
    /// an image, so a drawing on each of them would only take space.
    /// </summary>
    [Fact]
    public async Task Page_Should_ReplaceMissingImages_OfRealArticles()
    {
        // Arrange
        IRenderedComponent<LiveFeedPage> page = RenderPage($"{REAL_ARTICLE}, {ARTICLE_WITHOUT_IMAGE}, {DEMO_ARTICLE}");

        // Act
        IReadOnlyList<IElement> cards = await SearchAsync(page);

        // Assert
        Assert.Equal("https://news.example.com/1.jpg", cards[0].QuerySelector("img")?.GetAttribute("src"));
        Assert.Equal([0, 1, 0], cards.Select(card => card.QuerySelectorAll(".article-image--missing").Length));
        Assert.Null(cards[2].QuerySelector(".article-image"));
    }

    /// <summary>
    /// Tests that the page shows the latest news without a search, and that resetting the filters shows them again. The
    /// heading always tells which articles these are.
    /// </summary>
    [Fact]
    public async Task Page_Should_ShowLatestNews_UntilUserSearches()
    {
        // Act & Assert: open the page
        IRenderedComponent<LiveFeedPage> page = RenderPage(REAL_ARTICLE);
        page.WaitForAssertion(() => Assert.Single(page.FindAll("article.live-feed-article-card")));
        Assert.Equal("Neueste Nachrichten", page.Find("h2").TextContent);

        // Act & Assert: search
        page.Find("input[type=search]").Input("energie");
        Assert.Single(await SearchAsync(page));
        Assert.Equal("Suchergebnisse", page.Find("h2").TextContent);

        // Act & Assert: reset
        await page.Find(".live-feed-btn-clear").ClickAsync();
        page.WaitForAssertion(() => Assert.Equal("Neueste Nachrichten", page.Find("h2").TextContent));
        Assert.Equal(string.Empty, page.Find("input[type=search]").GetAttribute("value") ?? string.Empty);
        Assert.Equal(3, _api.Requests.Count);
    }

    /// <summary>
    /// Tests that the page explains why it is empty. Without filters, changing them would not help.
    /// </summary>
    [Fact]
    public async Task Page_Should_ExplainMissingArticles()
    {
        // Act & Assert: the latest news
        IRenderedComponent<LiveFeedPage> page = RenderPage("");
        Assert.Contains("keine neuen Nachrichten", page.WaitForElement(".live-feed-empty-text").TextContent);

        // Act & Assert: a search
        page.Find("input[type=search]").Input("energie");
        Assert.Empty(await SearchAsync(page));
        Assert.Contains("weniger Filtern", page.Find(".live-feed-empty-text").TextContent);
    }
}

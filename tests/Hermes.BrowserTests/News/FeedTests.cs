namespace Hermes.BrowserTests.News;

/// <summary>
/// Tests the live feed in a real browser.
/// </summary>
public sealed class FeedTests(BrowserFixture fixture) : BrowserTest(fixture)
{
    private const string ARTICLES =
        """
        [
          { "title": "Bild vorhanden", "link": "https://news.test/1", "isDemo": false, "imageUrl": "https://news.test/image.gif" },
          { "title": "Bild gesperrt", "link": "https://news.test/2", "isDemo": false, "imageUrl": "https://news.test/blocked.png" },
          { "title": "Ohne Bild", "link": "https://news.test/3", "isDemo": false }
        ]
        """;

    /// <summary>A GIF with one pixel.</summary>
    private const string IMAGE = "R0lGODlhAQABAIAAAAAAAP///yH5BAEAAAAALAAAAAABAAEAAAIBRAA7";

    /// <summary>
    /// Tests that a drawing replaces images that are missing or that their website blocks for others. Like some real ones, this
    /// website answers with an error page. Browsers would otherwise show a symbol for a broken image. All cards have the same
    /// layout.
    /// </summary>
    [Fact]
    public async Task Missing_images_are_replaced()
    {
        // Arrange
        await Page.RouteAsync("**/api/v1/news/preview", route => route.FulfillAsync(new() { ContentType = "application/json", Body = ARTICLES }));
        await Page.RouteAsync("https://news.test/image.gif", route => route.FulfillAsync(new() { ContentType = "image/gif", BodyBytes = Convert.FromBase64String(IMAGE) }));
        await Page.RouteAsync("https://news.test/blocked.png", route => route.FulfillAsync(new() { Status = 405, ContentType = "text/html", Body = "Not allowed" }));
        await RegisterAsync();

        // Act
        await Page.GotoAsync("/feed");

        // Assert
        ILocator articles = Page.GetByRole(AriaRole.Article);
        ILocator missing = Page.Locator(".article-image--missing");
        await Expect(articles).ToHaveCountAsync(3);
        await Expect(missing).ToHaveCountAsync(2);
        await Expect(articles.Filter(new() { HasText = "Bild vorhanden" }).Locator("img")).ToHaveJSPropertyAsync("naturalWidth", 1);
        await Expect(articles.Filter(new() { HasText = "Bild gesperrt" }).Locator(".article-image--missing")).ToBeVisibleAsync();
        await Expect(articles.Filter(new() { HasText = "Ohne Bild" }).Locator(".article-image--missing")).ToBeVisibleAsync();
        int[] heights = await articles.Locator(".article-image").EvaluateAllAsync<int[]>("images => images.map(image => image.clientHeight)");
        Assert.Equal([180, 180, 180], heights);
    }
}

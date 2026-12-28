namespace Hermes.WebFrontend.Client.Tests.Components.News;

/// <summary>
/// bUnit tests verifying when <see cref="ArticleImage"/> shows the image of an article, and when a drawing instead.
/// </summary>
public sealed class ArticleImageTests : BunitContext
{
    private const string URL = "https://news.example.com/1.jpg";

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    public void Image_Should_BeDrawing_WithoutUrl(string? url)
    {
        // Act
        IRenderedComponent<ArticleImage> image = Render<ArticleImage>(parameters => parameters.Add(p => p.Url, url));

        // Assert: screen readers skip it
        Assert.Equal("true", image.Find(".article-image--missing").GetAttribute("aria-hidden"));
        Assert.Empty(image.FindAll("img"));
    }

    /// <summary>
    /// Tests that a drawing replaces an image that does not load, e.g. because its website does not allow this. The component
    /// can get another article afterwards, whose image must be visible again.
    /// </summary>
    [Fact]
    public async Task Image_Should_BeDrawing_UntilUrlChanges_IfLoadingFails()
    {
        // Arrange
        IRenderedComponent<ArticleImage> image = Render<ArticleImage>(parameters => parameters.Add(p => p.Url, URL));
        Assert.Equal((URL, ""), (image.Find("img").GetAttribute("src"), image.Find("img").GetAttribute("alt")));
        Assert.Empty(image.FindAll(".article-image--missing"));

        // Act & Assert: loading fails
        await image.Find("img").TriggerEventAsync("onerror", new Microsoft.AspNetCore.Components.Web.ErrorEventArgs());
        Assert.NotNull(image.Find(".article-image--missing"));
        Assert.Empty(image.FindAll("img"));

        // Act & Assert: another article
        image.Render(parameters => parameters.Add(p => p.Url, "https://news.example.com/2.jpg"));
        Assert.Equal("https://news.example.com/2.jpg", image.Find("img").GetAttribute("src"));
        Assert.Empty(image.FindAll(".article-image--missing"));
    }
}

namespace Hermes.UnitTests.Application.Services.Newsletter;

/// <summary>
/// Contains unit tests for how <see cref="NewsletterArticleSelector"/> recognizes duplicates.
/// </summary>
public sealed class NewsletterArticleSelectorTests
{
    /// <summary>
    /// Tests which articles count as the same one: those with the same address, or with the same title on the same website.
    /// Short titles are not compared, because different articles can have the same one, e.g. "Live-Ticker". If an address
    /// only contains a number after "?", the articles are different. One of them used to be missing in the newsletter.
    /// </summary>
    [Theory]
    [InlineData("https://www.example.test/1?utm_source=x", "Erster Titel", "https://example.test/1/", "Zweiter Titel", true)]
    [InlineData("https://example.test/1?id=1", "Erster Titel", "https://example.test/1?id=2", "Zweiter Titel", false)]
    [InlineData("https://example.test/1?1", "Erster Titel", "https://example.test/1?2", "Zweiter Titel", false)]
    [InlineData("https://www.example.test/1", "Bahn: Neue Züge im Tests1!", "https://example.test/2", "bahn  neue züge im tests1", false)]
    [InlineData("https://www.example.test/1", "Bahn: Neue Züge im Tests 1!", "https://example.test/2", "bahn  neue züge im tests 1", true)]
    [InlineData("https://example.test/1", "Bahn-Streik im Fernverkehr", "https://example.test/2", "Bahn Streik im Fernverkehr", true)]
    [InlineData("https://example.test/1", "Bahn: Neue Züge im Fernverkehr", "https://other.test/1", "Bahn: Neue Züge im Fernverkehr", false)]
    [InlineData("", "Bahn: Neue Züge im Fernverkehr", "", "Bahn: Neue Züge im Fernverkehr", true)]
    [InlineData("", "Bahn: Neue Züge im Fernverkehr", "", "Bahn: Neue Busse im Nahverkehr", false)]
    public void Deduplicate_Should_OnlyRemoveDuplicates(string url1, string title1, string url2, string title2, bool isDuplicate)
    {
        // Arrange
        List<NewsArticle> articles = [new("1", url1, title1, "", [], null), new("2", url2, title2, "", [], null)];

        // Act
        IReadOnlyList<NewsArticle> result = NewsletterArticleSelector.Deduplicate(articles);

        // Assert
        Assert.Equal(isDuplicate ? "1" : "1, 2", string.Join(", ", result.Select(article => article.ArticleId)));
    }

    /// <summary>
    /// Tests that only differences without a meaning are ignored in addresses, e.g. tracking parameters and the order.
    /// </summary>
    [Theory]
    [InlineData(" HTTPS://WWW.Example.test/Article/ ", "https://example.test/Article")]
    [InlineData("https://example.test", "https://example.test/")]
    [InlineData("https://example.test/1?utm_source=x&id=5&FBCLID=y&ref#top", "https://example.test/1?id=5")]
    [InlineData("https://example.test/1?utm_medium=1&utm_campaign=1&utm_term=1&utm_content=1&gclid=1", "https://example.test/1")]
    [InlineData("https://example.test/1?source=1&ncid=1&ocid=1&cmpid=1", "https://example.test/1")]
    [InlineData("https://example.test/1?b=2&a=1&12345", "https://example.test/1?12345&a=1&b=2")]
    [InlineData("https://example.test/1?id=1&id=2", "https://example.test/1?id=1&id=2")]
    [InlineData("https://example.test/1?q=K%C3%B6ln+%26+Bonn", "https://example.test/1?q=K%C3%B6ln%20%26%20Bonn")]
    [InlineData("no address/", "no address")]
    [InlineData(" ", "")]
    [InlineData(null, "")]
    public void NormalizeUrl_Should_OnlyIgnoreDifferencesWithoutMeaning(string? url, string expected) =>
        Assert.Equal(expected, NewsletterArticleSelector.NormalizeUrl(url));
}

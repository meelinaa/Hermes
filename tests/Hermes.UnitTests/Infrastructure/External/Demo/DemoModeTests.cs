using Hermes.Application.DTOs.NewsArticle;
using Hermes.Application.Mapping;
using Hermes.Application.Options.External;
using Hermes.Application.Ports.Outbound.External;
using Hermes.Domain.Enums;
using Hermes.Infrastructure;
using Hermes.Infrastructure.Adapters.Outbound.External.Demo;
using Hermes.Infrastructure.Adapters.Outbound.External.NewsApi.Client;
using Hermes.UnitTests.TestHelpers;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Xunit;

namespace Hermes.UnitTests.Infrastructure.External.Demo;

/// <summary>
/// Contains unit tests for demo mode: the articles made up by <see cref="DemoNewsArticleProvider"/>, when it is used, and
/// the warning at startup (M24).
/// </summary>
public sealed class DemoModeTests
{
    /// <summary>Searches for comma-separated keywords and categories.</summary>
    private static Task<IReadOnlyList<NewsArticle>> SearchAsync(string keywords = "", string categories = "") =>
        new DemoNewsArticleProvider().GetLatestAsync(new NewsArticleQueryDto
        {
            Keywords = keywords.Split(',', StringSplitOptions.RemoveEmptyEntries),
            Categories = categories.Split(',', StringSplitOptions.RemoveEmptyEntries)
        });

    /// <summary>
    /// Tests that demo mode supports every filter, e.g. a language without a keyword. Like the real search, it needs at
    /// least one.
    /// </summary>
    [Fact]
    public void GetSupport_Should_AcceptAnyFilter()
    {
        DemoNewsArticleProvider sut = new();
        NewsArticleQueryDto[] supported =
        [
            new() { Keywords = ["energie"] },
            new() { Categories = ["food"] },
            new() { Languages = ["pl"] },
            new() { Countries = ["jp"] }
        ];

        Assert.All(supported, query => Assert.Equal(NewsQuerySupport.Supported, sut.GetSupport(query)));
        Assert.Equal(NewsQuerySupport.KeywordRequired, sut.GetSupport(new NewsArticleQueryDto()));
    }

    /// <summary>
    /// Tests that every article says that it is made up, and has no link or image. The description must still say so after
    /// the newsletter has shortened it to 150 characters.
    /// </summary>
    [Fact]
    public async Task GetLatestAsync_Should_OnlyReturnMarkedArticlesWithoutLinksOrImages()
    {
        IReadOnlyList<NewsArticle> articles = await SearchAsync("energie");

        Assert.Equal(6, articles.Count);
        Assert.All(articles, article =>
        {
            Assert.True(article.IsDemo);
            Assert.StartsWith("Demo: ", article.Title);
            Assert.StartsWith("Dieser Artikel ist erfunden", article.Description);
            Assert.InRange(article.Description!.Length, 1, 150);
            Assert.Null(article.Link);
            Assert.Null(article.ImageUrl);
        });
    }

    /// <summary>
    /// Tests that the articles match the search: keywords first, then categories, then a general topic. Each topic is used
    /// once before the next kind of article, and repeated topics are ignored.
    /// </summary>
    [Theory]
    [InlineData("energie,künstliche intelligenz,ENERGIE", "", "Neues zum Thema „energie“", "Neues zum Thema „künstliche intelligenz“", 9)]
    [InlineData("energie", "technology", "Neues zum Thema „energie“", "Hintergründe zum Thema „energie“", 6)]
    [InlineData("", "technology,food", "Neues zum Thema „Technologie“", "Neues zum Thema „Essen und Trinken“", 9)]
    [InlineData("", "", "Neues zum Thema „Tagesgeschehen“", "Hintergründe zum Thema „Tagesgeschehen“", 6)]
    public async Task GetLatestAsync_Should_MatchSearch(string keywords, string categories, string firstTitle, string secondTitle, int count)
    {
        string[] categoryList = categories.Split(',', StringSplitOptions.RemoveEmptyEntries);

        IReadOnlyList<NewsArticle> articles = await SearchAsync(keywords, categories);

        Assert.Equal($"Demo: {firstTitle}", articles[0].Title);
        Assert.Equal($"Demo: {secondTitle}", articles[1].Title);
        Assert.Equal(count, articles.Count);
        Assert.Equal(count, articles.Select(article => article.Title).Distinct(StringComparer.OrdinalIgnoreCase).Count());
        Assert.Equal(categoryList.FirstOrDefault(), articles[0].Category?.Single());
        Assert.Equal(categoryList.LastOrDefault(), articles[1].Category?.Single());
    }

    /// <summary>
    /// Tests that a search for many keywords still returns only a few articles.
    /// </summary>
    [Fact]
    public async Task GetLatestAsync_Should_LimitArticles_When_SearchHasManyKeywords()
    {
        IReadOnlyList<NewsArticle> articles = await SearchAsync(string.Join(',', Enumerable.Range(1, 20)));

        Assert.Equal(9, articles.Count);
    }

    /// <summary>
    /// Tests that every category has its own German name. "Other" and "top" use the general topic.
    /// </summary>
    [Fact]
    public async Task GetLatestAsync_Should_UseOwnTopicForEachCategory()
    {
        HashSet<string?> titles = [];
        foreach (NewsCategory category in Enum.GetValues<NewsCategory>())
            titles.Add((await SearchAsync(categories: NewsCategoryMapper.ToApiString(category)))[0].Title);

        Assert.Equal(Enum.GetValues<NewsCategory>().Length - 1, titles.Count);
        Assert.Contains("Demo: Neues zum Thema „Tagesgeschehen“", titles);
    }

    /// <summary>
    /// Tests that articles are only made up in demo mode, and that the host then logs a warning at startup.
    /// </summary>
    [Theory]
    [InlineData(false, typeof(NewsApiClient), 0)]
    [InlineData(true, typeof(DemoNewsArticleProvider), 1)]
    public async Task Host_Should_OnlyMakeUpArticlesAndWarn_When_DemoModeIsOn(bool demoMode, Type expectedProvider, int expectedWarnings)
    {
        // Arrange
        CapturingLogger<DemoModeStartupWarning> logger = new();
        ServiceCollection services = new();
        services.AddLogging();
        services.AddSingleton<ILogger<DemoModeStartupWarning>>(logger);
        services.AddSingleton<IConfiguration>(new ConfigurationBuilder().Build());
        services.Configure<NewsApiOptions>(options => options.DemoMode = demoMode);
        services.AddHermesNewsApiClient();
        await using ServiceProvider provider = services.BuildServiceProvider();

        // Act
        foreach (IHostedService service in provider.GetServices<IHostedService>())
            await service.StartAsync(CancellationToken.None);

        // Assert
        Assert.IsType(expectedProvider, provider.GetRequiredService<INewsArticleProvider>());
        Assert.Equal(expectedWarnings, logger.Entries.Count(entry => entry.Level == LogLevel.Warning));
    }
}

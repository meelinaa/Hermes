using FluentResults;
using Hermes.Application.DTOs.NewsArticle;
using Hermes.Application.Errors;
using Hermes.Application.Options.External;
using Hermes.Application.Services.Newsletter;
using Hermes.Domain.Entities;
using Hermes.Domain.Enums;
using Hermes.Domain.Exceptions;
using Hermes.Domain.ValueObjects;
using Hermes.UnitTests.TestHelpers;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using Moq;
using Xunit;
using Hermes.Application.Ports.Outbound.External;
using Hermes.Application.Ports.Outbound.Persistence;

namespace Hermes.UnitTests.Application.Services.Newsletter;

/// <summary>
/// Contains unit tests for <see cref="ArticleFetchingService"/>,
/// testing external API query constructions, failed and empty searches, required filters, demo mode,
/// and the daily limits of the news API.
/// </summary>
public sealed class ArticleFetchingServiceTests
{
    private static readonly UserId _userId = new(7);

    /// <summary>The evening of December 1, 2026, 2.5 hours before the next day in UTC.</summary>
    private static readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 1, 21, 30, 0, TimeSpan.Zero));

    private readonly Mock<INewsApiUsageStore> _usage = new();
    private readonly FakePreviewCache _cache = new();
    private readonly CapturingLogger<ArticleFetchingService> _logger = new();

    public ArticleFetchingServiceTests() =>
        _usage.Setup(u => u.TryReserveRequestAsync(It.IsAny<DateOnly>(), It.IsAny<IReadOnlyList<NewsApiUsageLimit>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(true);

    private ArticleFetchingService CreateSut(
        INewsArticleProvider? provider = null,
        string? apiKey = "valid-api-key",
        int previewCacheMinutes = 10,
        bool demoMode = false)
    {
        IOptions<NewsDataIoOptions> options = Options.Create(new NewsDataIoOptions
        {
            Key = apiKey,
            DemoMode = demoMode,
            PreviewCacheMinutes = previewCacheMinutes
        });
        return new ArticleFetchingService(provider ?? Mock.Of<INewsArticleProvider>(), _usage.Object, _cache, options, _time, _logger);
    }

    private static Mock<INewsArticleProvider> CreateProvider()
    {
        Mock<INewsArticleProvider> provider = new();
        provider.Setup(p => p.GetLatestAsync(It.IsAny<NewsArticleQueryDto>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync([new NewsArticle("live-1", "https://news", "Live Title", "Live Desc", ["sports"], null)]);
        return provider;
    }

    private void RejectRequests() =>
        _usage.Setup(u => u.TryReserveRequestAsync(It.IsAny<DateOnly>(), It.IsAny<IReadOnlyList<NewsApiUsageLimit>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(false);

    private void VerifyReserved(Times times, params NewsApiUsageLimit[] limits) =>
        _usage.Verify(
            u => u.TryReserveRequestAsync(
                new DateOnly(2026, 12, 1),
                It.Is<IReadOnlyList<NewsApiUsageLimit>>(actual => limits.Length == 0 || actual.SequenceEqual(limits)),
                It.IsAny<CancellationToken>()),
            times);

    private static void VerifyRequests(Mock<INewsArticleProvider> provider, int count) =>
        provider.Verify(p => p.GetLatestAsync(It.IsAny<NewsArticleQueryDto>(), It.IsAny<CancellationToken>()), Times.Exactly(count));

    /// <summary>A cache whose entries never expire.</summary>
    private sealed class FakePreviewCache : INewsPreviewCache
    {
        private readonly Dictionary<string, IReadOnlyList<NewsArticle>> _entries = [];

        public TimeSpan? LastDuration { get; private set; }

        public IReadOnlyList<NewsArticle>? Get(string key) => _entries.GetValueOrDefault(key);

        public void Set(string key, IReadOnlyList<NewsArticle> articles, TimeSpan duration)
        {
            _entries[key] = articles;
            LastDuration = duration;
        }
    }

    /// <summary>
    /// Tests that <see cref="ArticleFetchingService.FetchArticlesForSubscriptionAsync"/> throws an <see cref="InvalidOperationException"/>
    /// when the NewsData.io API key is null or whitespace.
    /// </summary>
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public async Task FetchArticlesForSubscriptionAsync_Should_ThrowInvalidOperationException_WhenApiKeyMissing(string? emptyKey)
    {
        // Arrange
        ArticleFetchingService sut = CreateSut(apiKey: emptyKey);
        NewsletterSubscription subscription = NewsletterSubscription.CreateForUser(new UserId(1));

        // Act & Assert
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            sut.FetchArticlesForSubscriptionAsync(subscription));
    }

    /// <summary>
    /// Tests that <see cref="ArticleFetchingService.FetchArticlesForSubscriptionAsync"/> returns an empty collection
    /// without querying the provider when the subscription has no filters configured.
    /// </summary>
    [Fact]
    public async Task FetchArticlesForSubscriptionAsync_Should_ReturnEmpty_WhenSubscriptionHasNoFilters()
    {
        // Arrange
        Mock<INewsArticleProvider> provider = new();
        ArticleFetchingService sut = CreateSut(provider.Object);
        NewsletterSubscription subscription = NewsletterSubscription.CreateForUser(new UserId(1));
        subscription.UpdateFilters(null, null, null, null);

        // Act
        IReadOnlyList<NewsArticle> articles = await sut.FetchArticlesForSubscriptionAsync(subscription);

        // Assert
        Assert.Empty(articles);
        provider.Verify(p => p.GetLatestAsync(It.IsAny<NewsArticleQueryDto>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    /// <summary>
    /// Tests that <see cref="ArticleFetchingService.FetchArticlesForSubscriptionAsync"/> constructs the query DTO
    /// with mapped ISO country codes, language codes, category strings, and OR-joined keywords.
    /// </summary>
    [Fact]
    public async Task FetchArticlesForSubscriptionAsync_Should_BuildQueryAndDelegateToProvider()
    {
        // Arrange
        Mock<INewsArticleProvider> provider = new();
        NewsArticleQueryDto? capturedQuery = null;
        provider.Setup(p => p.GetLatestAsync(It.IsAny<NewsArticleQueryDto>(), It.IsAny<CancellationToken>()))
            .Callback<NewsArticleQueryDto, CancellationToken>((q, _) => capturedQuery = q)
            .ReturnsAsync([new NewsArticle("art-1", "https://link", "Title", "Desc", ["technology"], "https://img")]);

        ArticleFetchingService sut = CreateSut(provider.Object);
        NewsletterSubscription subscription = NewsletterSubscription.CreateForUser(new UserId(1));
        subscription.UpdateFilters(
            keywords: ["ai", "dotnet"],
            categories: [NewsCategory.Technology],
            languages: [Language.German, Language.English],
            countries: [Country.Germany, Country.USA]);

        // Act
        IReadOnlyList<NewsArticle> articles = await sut.FetchArticlesForSubscriptionAsync(subscription);

        // Assert
        Assert.Single(articles);
        Assert.NotNull(capturedQuery);
        Assert.Equal("valid-api-key", capturedQuery!.ApiKey);
        Assert.Equal(["de", "us"], capturedQuery.Countries);
        Assert.Equal(["de", "en"], capturedQuery.Languages);
        Assert.Equal(["technology"], capturedQuery.Categories);
        Assert.Equal("ai OR dotnet", capturedQuery.KeywordsQuery);
    }

    /// <summary>
    /// Tests that <see cref="ArticleFetchingService.FetchPreviewArticlesAsync"/> throws <see cref="ArgumentNullException"/>
    /// when the request is null.
    /// </summary>
    [Fact]
    public async Task FetchPreviewArticlesAsync_Should_ThrowArgumentNullException_WhenRequestIsNull()
    {
        // Arrange
        ArticleFetchingService sut = CreateSut();

        // Act & Assert
        await Assert.ThrowsAsync<ArgumentNullException>(() => sut.FetchPreviewArticlesAsync(_userId, null!));
    }

    /// <summary>
    /// Tests that a live search without an API key fails without sending or counting a request, and that the log says why.
    /// </summary>
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public async Task FetchPreviewArticlesAsync_Should_FailAndLogReason_When_ApiKeyIsMissing(string? missingKey)
    {
        // Arrange
        Mock<INewsArticleProvider> provider = CreateProvider();

        // Act
        Result<IReadOnlyList<NewsArticle>> result = await CreateSut(provider.Object, apiKey: missingKey)
            .FetchPreviewArticlesAsync(_userId, new NewsPreviewRequestDto { Keywords = "football" });

        // Assert
        Assert.IsType<NewsSearchUnavailableError>(Assert.Single(result.Errors));
        Assert.Contains("NewsDataIo:Key is missing", Assert.Single(_logger.Entries).Message);
        VerifyRequests(provider, 0);
        VerifyReserved(Times.Never());
    }

    /// <summary>
    /// Tests that a failed request returns an error and that the log contains the reason. A timeout of the news API also
    /// counts as a failure, although it has the same exception type as a canceled search.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task FetchPreviewArticlesAsync_Should_FailAndLogReason_When_RequestFails(bool isTimeout)
    {
        // Arrange
        Exception failure = isTimeout ? new TaskCanceledException("Timeout") : new HttpRequestException("Provider offline");
        Mock<INewsArticleProvider> provider = new();
        provider.Setup(p => p.GetLatestAsync(It.IsAny<NewsArticleQueryDto>(), It.IsAny<CancellationToken>())).ThrowsAsync(failure);

        // Act
        Result<IReadOnlyList<NewsArticle>> result = await CreateSut(provider.Object)
            .FetchPreviewArticlesAsync(_userId, new NewsPreviewRequestDto { Keywords = "football" });

        // Assert
        Assert.IsType<NewsSearchUnavailableError>(Assert.Single(result.Errors));
        (LogLevel level, _, Exception? exception) = Assert.Single(_logger.Entries);
        Assert.Equal(LogLevel.Error, level);
        Assert.Same(failure, exception);
    }

    /// <summary>
    /// Tests that a search canceled by the caller is not treated or logged as a failure of the news API.
    /// </summary>
    [Fact]
    public async Task FetchPreviewArticlesAsync_Should_PassOnCancellation_When_CallerCancels()
    {
        // Arrange
        using CancellationTokenSource caller = new();
        Mock<INewsArticleProvider> provider = new();
        provider.Setup(p => p.GetLatestAsync(It.IsAny<NewsArticleQueryDto>(), It.IsAny<CancellationToken>()))
            .Callback(caller.Cancel)
            .ThrowsAsync(new OperationCanceledException(caller.Token));

        // Act & Assert
        await Assert.ThrowsAsync<OperationCanceledException>(() => CreateSut(provider.Object)
            .FetchPreviewArticlesAsync(_userId, new NewsPreviewRequestDto { Keywords = "football" }, caller.Token));
        Assert.Empty(_logger.Entries);
    }

    /// <summary>
    /// Tests that a search without a keyword, category, or country fails without sending or counting a request. Languages
    /// alone are not enough. This also applies in demo mode, so it behaves like the real search.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task FetchPreviewArticlesAsync_Should_FailWithoutRequest_When_FilterIsMissing(bool demoMode)
    {
        // Arrange
        Mock<INewsArticleProvider> provider = CreateProvider();
        ArticleFetchingService sut = CreateSut(provider.Object, demoMode: demoMode);
        NewsPreviewRequestDto[] requests =
        [
            new(),
            new() { Keywords = " ,; " },
            new() { Keywords = "", Categories = [], Countries = [], Languages = [Language.German] }
        ];

        // Act & Assert
        foreach (NewsPreviewRequestDto request in requests)
        {
            Result<IReadOnlyList<NewsArticle>> result = await sut.FetchPreviewArticlesAsync(_userId, request);
            Assert.IsType<NewsSearchFilterRequiredError>(Assert.Single(result.Errors));
        }

        VerifyRequests(provider, 0);
        VerifyReserved(Times.Never());
    }

    /// <summary>
    /// Tests that a single keyword, category, or country is enough for a search.
    /// </summary>
    [Fact]
    public async Task FetchPreviewArticlesAsync_Should_Search_When_OneFilterIsSet()
    {
        // Arrange
        Mock<INewsArticleProvider> provider = CreateProvider();
        ArticleFetchingService sut = CreateSut(provider.Object);
        NewsPreviewRequestDto[] requests =
        [
            new() { Keywords = "football" },
            new() { Categories = [NewsCategory.Sports] },
            new() { Countries = [Country.Germany] }
        ];

        // Act & Assert
        foreach (NewsPreviewRequestDto request in requests)
            Assert.True((await sut.FetchPreviewArticlesAsync(_userId, request)).IsSuccess);
        VerifyRequests(provider, 3);
    }

    /// <summary>
    /// Tests that demo mode needs no API key, does not count searches, and does not store their results.
    /// </summary>
    [Fact]
    public async Task FetchPreviewArticlesAsync_Should_NeedNoKeyLimitOrCache_When_DemoModeIsOn()
    {
        // Arrange
        RejectRequests();
        Mock<INewsArticleProvider> provider = CreateProvider();
        ArticleFetchingService sut = CreateSut(provider.Object, apiKey: null, demoMode: true);

        // Act & Assert
        for (int i = 0; i < 2; i++)
        {
            Result<IReadOnlyList<NewsArticle>> result = await sut.FetchPreviewArticlesAsync(_userId, new NewsPreviewRequestDto { Keywords = "football" });
            Assert.Equal("live-1", Assert.Single(result.Value).ArticleId);
        }

        VerifyRequests(provider, 2);
        VerifyReserved(Times.Never());
        Assert.Null(_cache.LastDuration);
    }

    /// <summary>
    /// Tests that newsletters in demo mode need no API key and do not count towards the daily limit.
    /// </summary>
    [Fact]
    public async Task FetchArticlesForSubscriptionAsync_Should_NeedNoKeyOrLimit_When_DemoModeIsOn()
    {
        // Arrange
        RejectRequests();
        ArticleFetchingService sut = CreateSut(CreateProvider().Object, apiKey: null, demoMode: true);

        // Act & Assert
        Assert.Equal("live-1", Assert.Single(await sut.FetchArticlesForSubscriptionAsync(CreateSubscription())).ArticleId);
        VerifyReserved(Times.Never());
    }

    /// <summary>
    /// Tests that <see cref="ArticleFetchingService.FetchPreviewArticlesAsync"/> returns provider results
    /// when the external API succeeds and returns articles.
    /// </summary>
    [Fact]
    public async Task FetchPreviewArticlesAsync_Should_ReturnProviderArticles_WhenApiSucceeds()
    {
        // Arrange
        Mock<INewsArticleProvider> provider = new();
        provider.Setup(p => p.GetLatestAsync(It.IsAny<NewsArticleQueryDto>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync([new NewsArticle("live-1", "https://news", "Live Title", "Live Desc", ["sports"], null)]);

        ArticleFetchingService sut = CreateSut(provider.Object);
        NewsPreviewRequestDto request = new()
        {
            Categories = [NewsCategory.Sports],
            Keywords = "football"
        };

        // Act
        IReadOnlyList<NewsArticle> articles = (await sut.FetchPreviewArticlesAsync(_userId, request)).Value;

        // Assert
        Assert.Single(articles);
        Assert.Equal("live-1", articles[0].ArticleId);
        Assert.Equal("Live Title", articles[0].Title);
    }

    /// <summary>
    /// Tests that a newsletter only counts towards the total limit, so it can use requests that live searches cannot.
    /// </summary>
    [Fact]
    public async Task FetchArticlesForSubscriptionAsync_Should_OnlyCountTowardsTotalLimit()
    {
        // Arrange
        Mock<INewsArticleProvider> provider = CreateProvider();

        // Act
        IReadOnlyList<NewsArticle> articles = await CreateSut(provider.Object).FetchArticlesForSubscriptionAsync(CreateSubscription());

        // Assert
        Assert.Single(articles);
        VerifyReserved(Times.Once(), new NewsApiUsageLimit("total", 100));
    }

    /// <summary>
    /// Tests that no request is sent for a newsletter after the total limit has been reached.
    /// </summary>
    [Fact]
    public async Task FetchArticlesForSubscriptionAsync_Should_ThrowWithoutSendingRequest_When_LimitReached()
    {
        // Arrange
        RejectRequests();
        Mock<INewsArticleProvider> provider = CreateProvider();

        // Act & Assert
        await Assert.ThrowsAsync<DailyQuotaExceededException>(() =>
            CreateSut(provider.Object).FetchArticlesForSubscriptionAsync(CreateSubscription()));
        VerifyRequests(provider, 0);
    }

    /// <summary>
    /// Tests that a live search counts for the user, for all live searches, and in total. The order prevents deadlocks.
    /// </summary>
    [Fact]
    public async Task FetchPreviewArticlesAsync_Should_CountTowardsAllLimits_InFixedOrder()
    {
        // Act
        await CreateSut(CreateProvider().Object).FetchPreviewArticlesAsync(_userId, new NewsPreviewRequestDto { Keywords = "football" });

        // Assert
        VerifyReserved(
            Times.Once(),
            new NewsApiUsageLimit("user:7", 10),
            new NewsApiUsageLimit("preview", 30),
            new NewsApiUsageLimit("total", 100));
    }

    /// <summary>
    /// Tests that a live search after the limit sends no request and fails with the time until the next day in UTC.
    /// </summary>
    [Fact]
    public async Task FetchPreviewArticlesAsync_Should_FailWithWaitTime_When_LimitReached()
    {
        // Arrange
        RejectRequests();
        Mock<INewsArticleProvider> provider = CreateProvider();

        // Act
        Result<IReadOnlyList<NewsArticle>> result = await CreateSut(provider.Object)
            .FetchPreviewArticlesAsync(_userId, new NewsPreviewRequestDto { Keywords = "football" });

        // Assert
        Assert.Equal(TimeSpan.FromHours(2.5), Assert.IsType<NewsPreviewLimitReachedError>(Assert.Single(result.Errors)).RetryAfter);
        VerifyRequests(provider, 0);
    }

    /// <summary>
    /// Tests that repeating a search uses the stored result, also for another user and when the limit has been reached.
    /// A different order of countries is a different search, because the news API only uses the first one.
    /// </summary>
    [Fact]
    public async Task FetchPreviewArticlesAsync_Should_ReuseResult_When_SearchIsRepeated()
    {
        // Arrange
        Mock<INewsArticleProvider> provider = CreateProvider();
        ArticleFetchingService sut = CreateSut(provider.Object);
        NewsPreviewRequestDto request = new() { Keywords = "football", Countries = [Country.Germany, Country.USA] };
        NewsPreviewRequestDto otherOrder = new() { Keywords = "football", Countries = [Country.USA, Country.Germany] };

        // Act & Assert 1: the same search
        Assert.True((await sut.FetchPreviewArticlesAsync(_userId, request)).IsSuccess);
        RejectRequests();
        Result<IReadOnlyList<NewsArticle>> repeated = await sut.FetchPreviewArticlesAsync(new UserId(8), request);
        Assert.Equal("live-1", Assert.Single(repeated.Value).ArticleId);
        VerifyRequests(provider, 1);
        VerifyReserved(Times.Once());
        Assert.Equal(TimeSpan.FromMinutes(10), _cache.LastDuration);

        // Act & Assert 2: a different search
        Assert.True((await sut.FetchPreviewArticlesAsync(_userId, otherOrder)).IsFailed);
    }

    /// <summary>
    /// Tests that a search without results returns an empty list. It is also reused, because it used a request as well.
    /// </summary>
    [Fact]
    public async Task FetchPreviewArticlesAsync_Should_ReuseResult_When_NothingWasFound()
    {
        // Arrange
        Mock<INewsArticleProvider> provider = new();
        provider.Setup(p => p.GetLatestAsync(It.IsAny<NewsArticleQueryDto>(), It.IsAny<CancellationToken>())).ReturnsAsync([]);
        ArticleFetchingService sut = CreateSut(provider.Object);

        // Act & Assert
        for (int i = 0; i < 2; i++)
            Assert.Empty((await sut.FetchPreviewArticlesAsync(_userId, new NewsPreviewRequestDto { Keywords = "football" })).Value);
        VerifyRequests(provider, 1);
    }

    /// <summary>
    /// Tests that results are not reused after an error or when reusing is turned off.
    /// </summary>
    [Theory]
    [InlineData(true, 10)]
    [InlineData(false, 0)]
    public async Task FetchPreviewArticlesAsync_Should_NotReuseResult_When_RequestFailedOrCacheIsOff(bool requestFails, int previewCacheMinutes)
    {
        // Arrange
        Mock<INewsArticleProvider> provider = CreateProvider();
        if (requestFails)
            provider.Setup(p => p.GetLatestAsync(It.IsAny<NewsArticleQueryDto>(), It.IsAny<CancellationToken>()))
                .ThrowsAsync(new HttpRequestException("Provider offline"));
        ArticleFetchingService sut = CreateSut(provider.Object, previewCacheMinutes: previewCacheMinutes);

        // Act
        await sut.FetchPreviewArticlesAsync(_userId, new NewsPreviewRequestDto { Keywords = "football" });
        await sut.FetchPreviewArticlesAsync(_userId, new NewsPreviewRequestDto { Keywords = "football" });

        // Assert
        VerifyRequests(provider, 2);
        VerifyReserved(Times.Exactly(2));
    }

    private static NewsletterSubscription CreateSubscription()
    {
        NewsletterSubscription subscription = NewsletterSubscription.CreateForUser(_userId);
        subscription.UpdateFilters(["ai"], null, null, null);
        return subscription;
    }
}

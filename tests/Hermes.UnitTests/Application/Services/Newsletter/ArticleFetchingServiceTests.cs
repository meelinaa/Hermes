namespace Hermes.UnitTests.Application.Services.Newsletter;

/// <summary>
/// Contains unit tests for <see cref="ArticleFetchingService"/>,
/// testing unsupported queries, failed and empty searches, demo mode,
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
        int latestNewsCacheMinutes = 60,
        bool demoMode = false)
    {
        IOptions<NewsApiOptions> options = Options.Create(new NewsApiOptions
        {
            Key = apiKey,
            DemoMode = demoMode,
            PreviewCacheMinutes = previewCacheMinutes,
            LatestNewsCacheMinutes = latestNewsCacheMinutes
        });
        return new ArticleFetchingService(provider ?? Mock.Of<INewsArticleProvider>(), _usage.Object, _cache, options, _time, _logger);
    }

    private static Mock<INewsArticleProvider> CreateProvider(NewsQuerySupport support = NewsQuerySupport.Supported)
    {
        Mock<INewsArticleProvider> provider = new();
        provider.Setup(p => p.GetSupport(It.IsAny<NewsArticleQueryDto>())).Returns(support);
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
    /// when the API key is null or whitespace.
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
    /// Tests that a newsletter with filters that the news API cannot answer is skipped. This sends and counts no request, and
    /// the log says why.
    /// </summary>
    [Theory]
    [InlineData(NewsQuerySupport.KeywordRequired)]
    [InlineData(NewsQuerySupport.UnsupportedFilter)]
    public async Task FetchArticlesForSubscriptionAsync_Should_SkipAndLogReason_When_QueryIsNotSupported(NewsQuerySupport support)
    {
        // Arrange
        Mock<INewsArticleProvider> provider = CreateProvider(support);

        // Act
        IReadOnlyList<NewsArticle> articles = await CreateSut(provider.Object).FetchArticlesForSubscriptionAsync(CreateSubscription());

        // Assert
        Assert.Empty(articles);
        Assert.Contains(support.ToString(), Assert.Single(_logger.Entries).Message);
        VerifyRequests(provider, 0);
        VerifyReserved(Times.Never());
    }

    /// <summary>
    /// Tests that <see cref="ArticleFetchingService.FetchArticlesForSubscriptionAsync"/> constructs the query DTO
    /// with mapped ISO country codes, language codes, category strings, and keywords.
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
        Assert.Equal([Country.Germany, Country.USA], capturedQuery!.Countries);
        Assert.Equal([Language.German, Language.English], capturedQuery.Languages);
        Assert.Equal([NewsCategory.Technology], capturedQuery.Categories);
        Assert.Equal(["ai", "dotnet"], capturedQuery.Keywords);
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
        Assert.Contains("NewsApi:Key is missing", Assert.Single(_logger.Entries).Message);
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
    /// Tests that a search that the provider cannot answer fails with the reason. This sends and counts no request. Demo
    /// mode also asks its provider.
    /// </summary>
    [Theory]
    [InlineData(NewsQuerySupport.KeywordRequired, typeof(NewsKeywordRequiredError), false)]
    [InlineData(NewsQuerySupport.UnsupportedFilter, typeof(UnsupportedNewsFilterError), false)]
    [InlineData(NewsQuerySupport.KeywordRequired, typeof(NewsKeywordRequiredError), true)]
    public async Task FetchPreviewArticlesAsync_Should_FailWithoutRequest_When_QueryIsNotSupported(
        NewsQuerySupport support, Type expectedError, bool demoMode)
    {
        // Arrange
        Mock<INewsArticleProvider> provider = CreateProvider(support);

        // Act
        Result<IReadOnlyList<NewsArticle>> result = await CreateSut(provider.Object, demoMode: demoMode)
            .FetchPreviewArticlesAsync(_userId, new NewsPreviewRequestDto());

        // Assert
        Assert.IsType(expectedError, Assert.Single(result.Errors));
        VerifyRequests(provider, 0);
        VerifyReserved(Times.Never());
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
    /// The preview of a newsletter searches with its filters, like the mail. But somebody asks for it, so it counts as a live
    /// search: it has the limits of live searches and shares their cache.
    /// </summary>
    [Fact]
    public async Task FetchNewsletterPreviewArticlesAsync_Should_SearchWithFiltersOfNewsletter_AsLiveSearch()
    {
        // Arrange
        Mock<INewsArticleProvider> provider = CreateProvider();
        NewsArticleQueryDto? query = null;
        provider.Setup(p => p.GetLatestAsync(It.IsAny<NewsArticleQueryDto>(), It.IsAny<CancellationToken>()))
            .Callback<NewsArticleQueryDto, CancellationToken>((q, _) => query = q)
            .ReturnsAsync([new NewsArticle("live-1", "https://news", "Live Title", "Live Desc", ["sports"], null)]);
        ArticleFetchingService sut = CreateSut(provider.Object);
        NewsletterSubscription subscription = NewsletterSubscription.CreateForUser(_userId);
        subscription.UpdateFilters(["ai", "dotnet"], [NewsCategory.Technology], [Language.German], [Country.Germany]);

        // Act
        Result<IReadOnlyList<NewsArticle>> result = await sut.FetchNewsletterPreviewArticlesAsync(_userId, subscription);

        // Assert
        Assert.Equal("live-1", Assert.Single(result.Value).ArticleId);
        Assert.Equal(["ai", "dotnet"], query!.Keywords);
        Assert.Equal([NewsCategory.Technology], query.Categories);
        Assert.Equal([Language.German], query.Languages);
        Assert.Equal([Country.Germany], query.Countries);
        VerifyReserved(
            Times.Once(),
            NewsApiUsageLimit.PreviewsOfUser(_userId, 10),
            NewsApiUsageLimit.Previews(30),
            NewsApiUsageLimit.Total(100));

        // Act & Assert: the same live search uses the stored result
        RejectRequests();
        NewsPreviewRequestDto sameSearch = new()
        {
            Keywords = "ai, dotnet",
            Categories = [NewsCategory.Technology],
            Languages = [Language.German],
            Countries = [Country.Germany],
        };
        Assert.True((await sut.FetchPreviewArticlesAsync(_userId, sameSearch)).IsSuccess);
        VerifyRequests(provider, 1);
    }

    [Fact]
    public async Task FetchNewsletterPreviewArticlesAsync_Should_Fail_When_LimitIsReached()
    {
        // Arrange
        RejectRequests();
        Mock<INewsArticleProvider> provider = CreateProvider();

        // Act
        Result<IReadOnlyList<NewsArticle>> result = await CreateSut(provider.Object)
            .FetchNewsletterPreviewArticlesAsync(_userId, CreateSubscription());

        // Assert
        Assert.IsType<NewsPreviewLimitReachedError>(Assert.Single(result.Errors));
        VerifyRequests(provider, 0);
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
    /// Tests that the latest news do not use up the searches of the user who opens the live feed first, and that everybody
    /// gets the same result for longer. Several languages count for the user, because there are many combinations.
    /// </summary>
    [Fact]
    public async Task FetchPreviewArticlesAsync_Should_ShareLatestNewsOfALanguage()
    {
        // Arrange
        Mock<INewsArticleProvider> provider = CreateProvider();
        ArticleFetchingService sut = CreateSut(provider.Object);

        // Act & Assert 1: one language
        Assert.True((await sut.FetchPreviewArticlesAsync(_userId, new NewsPreviewRequestDto { Languages = [Language.German] })).IsSuccess);
        VerifyReserved(Times.Once(), NewsApiUsageLimit.Previews(30), NewsApiUsageLimit.Total(100));
        Assert.Equal(TimeSpan.FromMinutes(60), _cache.LastDuration);
        Assert.True((await sut.FetchPreviewArticlesAsync(new UserId(8), new NewsPreviewRequestDto { Languages = [Language.German] })).IsSuccess);
        VerifyRequests(provider, 1);

        // Act & Assert 2: several languages
        NewsPreviewRequestDto severalLanguages = new() { Languages = [Language.German, Language.English] };
        Assert.True((await sut.FetchPreviewArticlesAsync(_userId, severalLanguages)).IsSuccess);
        VerifyReserved(
            Times.Once(), NewsApiUsageLimit.PreviewsOfUser(_userId, 10), NewsApiUsageLimit.Previews(30), NewsApiUsageLimit.Total(100));
        Assert.Equal(TimeSpan.FromMinutes(10), _cache.LastDuration);
    }

    /// <summary>
    /// Tests that the latest news are loaded each time if reusing them is turned off.
    /// </summary>
    [Fact]
    public async Task FetchPreviewArticlesAsync_Should_NotReuseLatestNews_When_TheirCacheIsOff()
    {
        // Arrange
        Mock<INewsArticleProvider> provider = CreateProvider();
        ArticleFetchingService sut = CreateSut(provider.Object, latestNewsCacheMinutes: 0);

        // Act
        for (int i = 0; i < 2; i++)
            await sut.FetchPreviewArticlesAsync(_userId, new NewsPreviewRequestDto { Languages = [Language.English] });

        // Assert
        VerifyRequests(provider, 2);
        Assert.Null(_cache.LastDuration);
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

namespace Hermes.UnitTests.Application.Services.Newsletter;

/// <summary>
/// Contains unit tests for <see cref="NewsletterDigestService"/> and <see cref="NewsletterDigestLoggingDecorator"/>,
/// verifying content truncation, HTML rendering requests, recipient resolution, and duplicate dispatch prevention.
/// </summary>
public sealed class NewsletterDigestServiceTests
{
    private const string EXPECTED_UNSUBSCRIBE_URL =
        "https://api.hermes.test/api/v1/newsletter-subscriptions/unsubscribe?token=signed-2-12";

    private static readonly DateTime _slotUtc = new(2026, 11, 30, 8, 0, 0, DateTimeKind.Utc);

    /// <summary>Creates the service with readable fake tokens (<c>signed-{userId}-{newsletterId}</c>) and test URLs.</summary>
    private static NewsletterDigestService CreateSut(
        IUserStore users,
        INewsletterSubscriptionStore newsletters,
        IArticleFetchingService articles,
        IEmailProvider email,
        INewsletterRenderer renderer,
        TimeProvider? timeProvider = null)
    {
        Mock<IUnsubscribeTokenProvider> tokens = new();
        tokens.Setup(provider => provider.CreateToken(It.IsAny<UserId>(), It.IsAny<NewsletterId>()))
            .Returns((UserId userId, NewsletterId newsletterId) => $"signed-{userId.Value}-{newsletterId.Value}");
        IOptions<HermesSiteUrlsOptions> siteUrls = Options.Create(new HermesSiteUrlsOptions
        {
            PublicBaseUrl = "https://hermes.test/",
            ApiBaseUrl = "https://api.hermes.test/",
            SupportEmail = "support@hermes.test",
        });
        return new NewsletterDigestService(
            users, newsletters, articles, email, renderer, tokens.Object, siteUrls,
            Options.Create(new NewsletterOptions()), timeProvider ?? TimeProvider.System);
    }

    private static NewsletterSubscription CreateNews(NewsletterId id, UserId userId, string[]? keywords = null, bool isEnabled = true)
    {
        NewsletterSubscription news = NewsletterSubscription.CreateForUser(userId);
        news.UpdateFilters(keywords, null, null, null);
        if (!isEnabled)
            news.Disable();
        news.SetId(id);
        return news;
    }

    /// <summary>
    /// Tests that <see cref="NewsletterDigestService.SendAsync"/> fails when either the user ID or newsletter ID is non-positive.
    /// </summary>
    [Theory]
    [InlineData(0, 1)]
    [InlineData(-1, 1)]
    [InlineData(1, 0)]
    [InlineData(1, -1)]
    public async Task SendAsync_Should_Fail_WhenUserOrNewsIdNotPositive(int userId, int newsId)
    {
        // Arrange
        NewsletterDigestService sut = CreateSut(Mock.Of<IUserStore>(), Mock.Of<INewsletterSubscriptionStore>(), Mock.Of<IArticleFetchingService>(), Mock.Of<IEmailProvider>(), Mock.Of<INewsletterRenderer>());

        // Act
        Result<bool> result = await sut.SendAsync(new UserId(userId), new NewsletterId(newsId), _slotUtc);

        // Assert
        Assert.True(result.IsFailed);
    }

    /// <summary>
    /// Tests that <see cref="NewsletterDigestService.SendAsync"/> returns Ok(false) when the user does not exist or has an empty email.
    /// </summary>
    [Fact]
    public async Task SendAsync_Should_ReturnFalse_WhenUserOrEmailMissing()
    {
        // Arrange
        Mock<IUserStore> users = new();
        users.Setup(store => store.GetUserEntityByIdAsync(new UserId(7), It.IsAny<CancellationToken>())).ReturnsAsync((User?)null);
        NewsletterDigestService sut = CreateSut(users.Object, Mock.Of<INewsletterSubscriptionStore>(), Mock.Of<IArticleFetchingService>(), Mock.Of<IEmailProvider>(), Mock.Of<INewsletterRenderer>());

        // Act
        Result<bool> result = await sut.SendAsync(new UserId(7), new NewsletterId(99), _slotUtc);

        // Assert
        Assert.True(result.IsSuccess);
        Assert.False(result.Value);
    }

    /// <summary>
    /// Tests that <see cref="NewsletterDigestService.SendAsync"/> returns Ok(false) when the newsletter subscription is disabled.
    /// </summary>
    [Fact]
    public async Task SendAsync_Should_ReturnFalse_WhenNewsDisabled()
    {
        // Arrange
        Mock<IUserStore> users = new();
        users.Setup(store => store.GetUserEntityByIdAsync(new UserId(1), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new User { Id = new UserId(1), Email = Email.Parse("off@b.c"), Name = "Off", IsEmailVerified = true });
        Mock<INewsletterSubscriptionStore> newsPort = new();
        newsPort.Setup(store => store.GetNewsByIdAsync(new UserId(1), new NewsletterId(42), It.IsAny<CancellationToken>()))
            .ReturnsAsync(CreateNews(new NewsletterId(42), new UserId(1), ["x"], isEnabled: false));

        NewsletterDigestService sut = CreateSut(users.Object, newsPort.Object, Mock.Of<IArticleFetchingService>(), Mock.Of<IEmailProvider>(), Mock.Of<INewsletterRenderer>());

        // Act
        Result<bool> result = await sut.SendAsync(new UserId(1), new NewsletterId(42), _slotUtc);

        // Assert
        Assert.True(result.IsSuccess);
        Assert.False(result.Value);
    }

    /// <summary>
    /// Tests that nothing is sent to an unverified address, and that the shared news API quota is not used for it.
    /// </summary>
    [Fact]
    public async Task SendAsync_Should_SkipWithoutFetchingArticles_When_EmailNotVerified()
    {
        // Arrange
        Mock<IUserStore> users = new();
        users.Setup(store => store.GetUserEntityByIdAsync(new UserId(6), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new User { Id = new UserId(6), Name = "Unverified", Email = Email.Parse("victim@test.com"), IsEmailVerified = false });
        Mock<INewsletterSubscriptionStore> newsletters = new();
        newsletters.Setup(store => store.GetNewsByIdAsync(new UserId(6), new NewsletterId(60), It.IsAny<CancellationToken>()))
            .ReturnsAsync(CreateNews(new NewsletterId(60), new UserId(6), ["x"]));
        Mock<IArticleFetchingService> articles = new();
        Mock<IEmailProvider> email = new();
        NewsletterDigestService sut = CreateSut(users.Object, newsletters.Object, articles.Object, email.Object, Mock.Of<INewsletterRenderer>());

        // Act
        Result<bool> result = await sut.SendAsync(new UserId(6), new NewsletterId(60), _slotUtc);

        // Assert
        Assert.True(result.IsSuccess);
        Assert.False(result.Value);
        articles.Verify(a => a.FetchArticlesForSubscriptionAsync(It.IsAny<NewsletterSubscription>(), It.IsAny<CancellationToken>()), Times.Never);
        email.Verify(e => e.SendAsync(It.IsAny<EmailMessageDto>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    /// <summary>
    /// Tests that <see cref="NewsletterDigestService.SendAsync"/> returns Ok(false) when no articles are available.
    /// </summary>
    [Fact]
    public async Task SendAsync_Should_ReturnFalse_WhenNoArticlesFound()
    {
        // Arrange
        Mock<IUserStore> users = new();
        users.Setup(u => u.GetUserEntityByIdAsync(It.IsAny<UserId>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new User { Id = new UserId(5), Name = "Alice", Email = Email.Parse("alice@test.com"), IsEmailVerified = true });
        Mock<INewsletterSubscriptionStore> newsStore = new();
        newsStore.Setup(s => s.GetNewsByIdAsync(It.IsAny<UserId>(), It.IsAny<NewsletterId>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(CreateNews(new NewsletterId(10), new UserId(5), ["test"], isEnabled: true));
        Mock<IArticleFetchingService> articleFetchingService = new();
        articleFetchingService.Setup(p => p.FetchArticlesForSubscriptionAsync(It.IsAny<NewsletterSubscription>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Array.Empty<NewsArticle>());

        NewsletterDigestService sut = CreateSut(users.Object, newsStore.Object, articleFetchingService.Object, Mock.Of<IEmailProvider>(), Mock.Of<INewsletterRenderer>());

        // Act
        Result<bool> result = await sut.SendAsync(new UserId(5), new NewsletterId(10), _slotUtc);

        // Assert
        Assert.True(result.IsSuccess);
        Assert.False(result.Value);
    }

    /// <summary>
    /// Tests that long descriptions are shortened, but emojis are never cut in half, because they have two characters.
    /// Mails used to contain a broken character instead.
    /// </summary>
    [Theory]
    [InlineData(150, "", 150, "")]
    [InlineData(151, "", 147, "...")]
    [InlineData(146, "🚆 Züge", 146, "...")]
    [InlineData(145, "🚆🚆🚆", 145, "🚆...")]
    public async Task SendAsync_Should_ShortenDescription(int letters, string ending, int expectedLetters, string expectedEnding)
    {
        // Arrange
        User user = new() { Id = new UserId(1), Name = "Erika", Email = Email.Parse("erika@example.test"), IsEmailVerified = true };
        Mock<IUserStore> users = new();
        users.Setup(store => store.GetUserEntityByIdAsync(user.Id, It.IsAny<CancellationToken>())).ReturnsAsync(user);
        Mock<INewsletterSubscriptionStore> newsletters = new();
        newsletters.Setup(store => store.GetNewsByIdAsync(user.Id, new NewsletterId(1), It.IsAny<CancellationToken>()))
            .ReturnsAsync(CreateNews(new NewsletterId(1), user.Id));
        Mock<IArticleFetchingService> news = new();
        news.Setup(service => service.FetchArticlesForSubscriptionAsync(It.IsAny<NewsletterSubscription>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync([new NewsArticle("1", "https://example.test/1", "Title", new string('a', letters) + ending, [], null)]);
        Mock<INewsletterRenderer> renderer = new();
        NewsletterDigestService sut = CreateSut(users.Object, newsletters.Object, news.Object, Mock.Of<IEmailProvider>(), renderer.Object);

        // Act
        Result<bool> result = await sut.SendAsync(user.Id, new NewsletterId(1), _slotUtc);

        // Assert
        Assert.True(result.Value);
        renderer.Verify(service => service.Render(
            It.Is<NewsletterRenderRequestDto>(request => request.Articles.Single().Content == new string('a', expectedLetters) + expectedEnding)));
    }

    /// <summary>
    /// Tests that <see cref="NewsletterDigestService.SendAsync"/> limits articles to 5 items,
    /// truncates descriptions longer than 150 characters with an ellipsis, falls back to default values for null metadata,
    /// and sends the rendered email.
    /// </summary>
    [Fact]
    public async Task SendAsync_Should_ProcessAndSendEmail_WhenArticlesAvailable()
    {
        // Arrange
        Mock<IUserStore> users = new();
        users.Setup(store => store.GetUserEntityByIdAsync(new UserId(2), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new User { Id = new UserId(2), Email = Email.Parse("digest@test.example"), Name = "Dieter", IsEmailVerified = true });

        Mock<INewsletterSubscriptionStore> newsPort = new();
        newsPort.Setup(store => store.GetNewsByIdAsync(new UserId(2), new NewsletterId(12), It.IsAny<CancellationToken>()))
            .ReturnsAsync(CreateNews(new NewsletterId(12), new UserId(2), ["Berlin"]));

        string longDescription = new('A', 200);
        List<NewsArticle> fetchedArticles = [
            new("1", "http://link1", "Title 1 Long Unique Headline Text", longDescription, ["technology"], "http://img1"),
            new("2", null, null, null, null, null), // Exercise all null fallbacks
            new("3", "http://link3", "Title 3 Long Unique Headline Text", "Short description", ["science"], null),
            new("4", "http://link4", "Title 4 Long Unique Headline Text", "Desc 4", null, null),
            new("5", "http://link5", "Title 5 Long Unique Headline Text", "Desc 5", null, null),
            new("6", "http://link6", "Title 6 Long Unique Headline Text", "Desc 6", null, null) // 6th article must be excluded (max 5)
        ];

        Mock<IArticleFetchingService> articles = new();
        articles.Setup(articleProvider => articleProvider.FetchArticlesForSubscriptionAsync(It.IsAny<NewsletterSubscription>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(fetchedArticles);

        NewsletterRenderRequestDto? capturedRenderRequest = null;
        EmailBodyDto body = new("<html>newsletter</html>", "newsletter");
        Mock<INewsletterRenderer> renderer = new();
        renderer.Setup(r => r.Render(It.IsAny<NewsletterRenderRequestDto>()))
            .Callback<NewsletterRenderRequestDto>(request => capturedRenderRequest = request)
            .Returns(body);

        EmailMessageDto? capturedEmail = null;
        Mock<IEmailProvider> email = new();
        email.Setup(emailSender => emailSender.SendAsync(It.IsAny<EmailMessageDto>(), It.IsAny<CancellationToken>()))
            .Callback<EmailMessageDto, CancellationToken>((msg, _) => capturedEmail = msg)
            .Returns(Task.CompletedTask);

        NewsletterDigestService sut = CreateSut(users.Object, newsPort.Object, articles.Object, email.Object, renderer.Object);

        // Act
        Result<bool> result = await sut.SendAsync(new UserId(2), new NewsletterId(12), _slotUtc);

        // Assert
        Assert.True(result.IsSuccess);
        Assert.True(result.Value);
        Assert.NotNull(capturedRenderRequest);
        Assert.Equal(5, capturedRenderRequest!.Articles.Count);

        // Only long descriptions are changed, and missing details are empty.
        Assert.Equal(
            [
                new NewsletterArticleItemDto(
                    "technology", "Title 1 Long Unique Headline Text", new string('A', 147) + "...", "http://link1", "http://img1"),
                new NewsletterArticleItemDto("News", "", "", "", "")
            ],
            capturedRenderRequest.Articles.Take(2));

        Assert.NotNull(capturedEmail);
        Assert.Equal(body, capturedEmail!.Body);
        Assert.Equal("Dieter", capturedEmail.To.DisplayName);
        Assert.Equal("digest@test.example", capturedEmail.To.Address);

        // The footer link and the mail client's unsubscribe button use the same signed link for this user and newsletter
        Assert.Equal(EXPECTED_UNSUBSCRIBE_URL, capturedRenderRequest.UnsubscribeUrl);
        Assert.Equal(EXPECTED_UNSUBSCRIBE_URL, capturedEmail.OneClickUnsubscribeUrl);
        Assert.Equal("https://hermes.test/news-settings", capturedRenderRequest.SettingsUrl);
    }

    /// <summary>
    /// Tests that the category only marks made-up articles, and that one of them is enough for the subject. The date
    /// and the time for the greeting are in German time. At 23:30 UTC, it is already the next day in Germany.
    /// </summary>
    [Theory]
    [InlineData(true, "[Demo] Hermes Newsletter (#12) — 02.12.2026", "Demo")]
    [InlineData(false, "Hermes Newsletter (#12) — 02.12.2026", "technology")]
    public async Task SendAsync_Should_OnlyMarkMadeUpArticles(bool isDemo, string expectedSubject, string expectedCategory)
    {
        // Arrange
        Mock<IUserStore> users = new();
        users.Setup(store => store.GetUserEntityByIdAsync(new UserId(2), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new User { Id = new UserId(2), Email = Email.Parse("digest@test.example"), Name = "Dieter", IsEmailVerified = true });
        Mock<INewsletterSubscriptionStore> newsletters = new();
        newsletters.Setup(store => store.GetNewsByIdAsync(new UserId(2), new NewsletterId(12), It.IsAny<CancellationToken>()))
            .ReturnsAsync(CreateNews(new NewsletterId(12), new UserId(2), ["Berlin"]));
        Mock<IArticleFetchingService> articles = new();
        articles.Setup(service => service.FetchArticlesForSubscriptionAsync(It.IsAny<NewsletterSubscription>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(
            [
                new NewsArticle("1", null, "Title", "Description", ["technology"], null, isDemo),
                new NewsArticle("2", null, "Other title", "Description", ["science"], null)
            ]);
        Mock<INewsletterRenderer> renderer = new();
        Mock<IEmailProvider> email = new();
        FakeTimeProvider time = new(new DateTimeOffset(2026, 12, 1, 23, 30, 0, TimeSpan.Zero));
        NewsletterDigestService sut = CreateSut(users.Object, newsletters.Object, articles.Object, email.Object, renderer.Object, time);

        // Act
        Result<bool> result = await sut.SendAsync(new UserId(2), new NewsletterId(12), time.GetUtcNow().UtcDateTime);

        // Assert
        Assert.True(result.Value);
        renderer.Verify(r => r.Render(
            It.Is<NewsletterRenderRequestDto>(request =>
                request.Articles[0].Category == expectedCategory
                && request.Articles[1].Category == "science"
                && request.LocalTime == new DateTime(2026, 12, 2, 0, 30, 0))));
        email.Verify(e => e.SendAsync(
            It.Is<EmailMessageDto>(mail => mail.Subject == expectedSubject), It.IsAny<CancellationToken>()));
    }

    /// <summary>
    /// Users with their own time zone get the date and the time in it. At 23:30 UTC, it is still the same day in New York.
    /// </summary>
    [Fact]
    public async Task SendAsync_Should_UseTimeZoneOfUser()
    {
        // Arrange
        Mock<IUserStore> users = new();
        User user = new() { Id = new UserId(2), Email = Email.Parse("digest@test.example"), Name = "Dieter", IsEmailVerified = true };
        user.ChangeTimeZone("America/New_York");
        users.Setup(store => store.GetUserEntityByIdAsync(new UserId(2), It.IsAny<CancellationToken>())).ReturnsAsync(user);
        Mock<INewsletterSubscriptionStore> newsletters = new();
        newsletters.Setup(store => store.GetNewsByIdAsync(new UserId(2), new NewsletterId(12), It.IsAny<CancellationToken>()))
            .ReturnsAsync(CreateNews(new NewsletterId(12), new UserId(2), ["Berlin"]));
        Mock<IArticleFetchingService> articles = new();
        articles.Setup(service => service.FetchArticlesForSubscriptionAsync(It.IsAny<NewsletterSubscription>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync([new NewsArticle("1", null, "Title", "Description", ["technology"], null)]);
        Mock<INewsletterRenderer> renderer = new();
        Mock<IEmailProvider> email = new();
        FakeTimeProvider time = new(new DateTimeOffset(2026, 12, 1, 23, 30, 0, TimeSpan.Zero));
        NewsletterDigestService sut = CreateSut(users.Object, newsletters.Object, articles.Object, email.Object, renderer.Object, time);

        // Act
        await sut.SendAsync(new UserId(2), new NewsletterId(12), time.GetUtcNow().UtcDateTime);

        // Assert
        renderer.Verify(r => r.Render(It.Is<NewsletterRenderRequestDto>(request => request.LocalTime == new DateTime(2026, 12, 1, 18, 30, 0))));
        email.Verify(e => e.SendAsync(
            It.Is<EmailMessageDto>(mail => mail.Subject == "Hermes Newsletter (#12) — 01.12.2026"), It.IsAny<CancellationToken>()));
    }
}

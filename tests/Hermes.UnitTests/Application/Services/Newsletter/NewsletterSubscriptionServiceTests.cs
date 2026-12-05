namespace Hermes.UnitTests.Application.Services.Newsletter;

public sealed class NewsletterSubscriptionServiceTests
{
    private static readonly IOptions<NewsletterOptions> _defaultNewsletterOpts = Options.Create(new NewsletterOptions());

    /// <summary>Tuesday, 10:30 in Berlin.</summary>
    private static readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 1, 9, 30, 0, TimeSpan.Zero));

    /// <summary>The next time of <see cref="CreateNews"/>: Monday, 10:00 in Berlin.</summary>
    private static readonly DateTime _nextMonday = new(2026, 12, 7, 9, 0, 0, DateTimeKind.Utc);

    /// <summary>Whether the last change from <see cref="CreateStore"/> was saved.</summary>
    private bool _isSaved;

    /// <summary>
    /// Creates the service. By default, the subscription owner is verified and the news API supports all filters.
    /// </summary>
    private static NewsletterSubscriptionService CreateSut(
        INewsletterPorts db,
        IUserStore? users = null,
        NewsQuerySupport support = NewsQuerySupport.Supported) =>
        new(
            db,
            users ?? CreateUserStore(isEmailVerified: true),
            Mock.Of<INewsArticleProvider>(provider => provider.GetSupport(It.IsAny<NewsArticleQueryDto>()) == support),
            _defaultNewsletterOpts,
            _time);

    private static IUserStore CreateUserStore(bool isEmailVerified)
    {
        Mock<IUserStore> users = new();
        users.Setup(store => store.GetUserByIdAsync(It.IsAny<UserId>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((UserId id, CancellationToken _) => new UserScopeDto { UserId = id.Value, IsEmailVerified = isEmailVerified });
        return users.Object;
    }

    private static NewsletterSubscription CreateNews(bool isEnabled = true, int id = 0)
    {
        NewsletterSubscription news = NewsletterSubscription.CreateForUser(new UserId(1));
        news.AssignDigestSchedule(ScheduleWindow.EnsureForDigestScheduling([Weekdays.Monday], [new TimeOnly(10, 0)]));
        news.SetId(new NewsletterId(id));
        if (!isEnabled)
            news.Disable();
        return news;
    }

    /// <summary>Creates a store with this subscription. A change is only saved if the service calls SaveAsync.</summary>
    private INewsletterPorts CreateStore(NewsletterSubscription news)
    {
        Mock<INewsletterSubscriptionChange> change = new();
        change.Setup(locked => locked.Newsletter).Returns(news);
        change.Setup(locked => locked.SaveAsync(It.IsAny<CancellationToken>())).Callback(() => _isSaved = true).Returns(Task.CompletedTask);
        Mock<INewsletterPorts> db = new();
        db.Setup(store => store.BeginChangeAsync(news.UserId, news.Id, It.IsAny<CancellationToken>()))
            .ReturnsAsync(() =>
            {
                _isSaved = false;
                return change.Object;
            });
        return db.Object;
    }

    /// <summary>The request of a form that keeps the schedule of <see cref="CreateNews"/>.</summary>
    private static UpdateNewsletterSubscriptionRequestDto CreateUpdate(params TimeOnly[] times) => new()
    {
        Keywords = ["climate"],
        Category = [NewsCategory.Science],
        Languages = [Language.German],
        Countries = [Country.Austria],
        SendOnWeekdays = [Weekdays.Monday],
        SendAtTimes = times.Length > 0 ? [.. times] : [new TimeOnly(10, 0)],
    };

    /// <summary>
    /// Tests that an active subscription is not stored if the news API cannot answer its filters, because its owner would
    /// never get a newsletter (M13). A paused one is stored, so an older one can still be turned off.
    /// </summary>
    [Theory]
    [InlineData(NewsQuerySupport.KeywordRequired, typeof(NewsKeywordRequiredError))]
    [InlineData(NewsQuerySupport.UnsupportedFilter, typeof(UnsupportedNewsFilterError))]
    public async Task Save_Should_OnlyStorePausedSubscription_When_FiltersAreNotSupported(NewsQuerySupport support, Type expectedError)
    {
        // Arrange
        NewsletterSubscription news = CreateNews(id: 5);
        NewsletterSubscriptionService sut = CreateSut(CreateStore(news), support: support);
        Mock<INewsletterPorts> emptyStore = new();

        // Act & Assert 1: active
        Assert.IsType(
            expectedError, Assert.Single((await CreateSut(emptyStore.Object, support: support).SetNewsAsync(CreateNews())).Errors));
        emptyStore.VerifyNoOtherCalls();
        Assert.IsType(expectedError, Assert.Single((await sut.SetNewsEnabledAsync(news.UserId, news.Id, isEnabled: true)).Errors));
        Assert.False(_isSaved);

        // Act & Assert 2: paused
        Assert.True((await sut.SetNewsEnabledAsync(news.UserId, news.Id, isEnabled: false)).IsSuccess);
        Assert.True(_isSaved);
    }

    [Fact]
    public async Task SetNewsAsync_Should_Fail_WhenNewsNull()
    {
        NewsletterSubscriptionService sut = CreateSut(Mock.Of<INewsletterPorts>());

        Result<NewsletterId> result = await sut.SetNewsAsync(null!);

        Assert.True(result.IsFailed);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-4)]
    public async Task SetNewsAsync_Should_Fail_WhenOwningUserIdNonPositive(int invalidUserId)
    {
        Mock<INewsletterPorts> db = new();
        NewsletterSubscriptionService sut = CreateSut(db.Object);
        NewsletterSubscription news = NewsletterSubscription.CreateForUser(new UserId(1));
        news.SetUserId(new UserId(invalidUserId));
        news.AssignDigestSchedule(Hermes.Domain.ValueObjects.ScheduleWindow.EnsureForDigestScheduling([Weekdays.Monday], [new TimeOnly(10, 0)]));

        Result<NewsletterId> result = await sut.SetNewsAsync(news);

        Assert.True(result.IsFailed);
        db.VerifyNoOtherCalls();
    }

    /// <summary>
    /// Tests that a new subscription is stored together with the time of its first newsletter (L7). The worker could
    /// otherwise see it without this time and send a newsletter right away.
    /// </summary>
    [Fact]
    public async Task SetNewsAsync_Should_StoreFirstNewsletter_And_ReturnNewId()
    {
        // Arrange
        Mock<INewsletterPorts> db = new();
        DateTime? storedSlot = null;
        db.Setup(store => store.TrySetNewsAsync(
                It.IsAny<NewsletterSubscription>(), NewsletterSubscription.MAX_SUBSCRIPTIONS_PER_USER, It.IsAny<CancellationToken>()))
            .Callback((NewsletterSubscription news, int _, CancellationToken _) =>
            {
                storedSlot = news.NextDigestSlotUtc;
                news.SetId(new NewsletterId(55));
            })
            .ReturnsAsync(true);

        // Act
        Result<NewsletterId> result = await CreateSut(db.Object).SetNewsAsync(CreateNews());

        // Assert
        Assert.Equal(55, result.Value.Value);
        Assert.Equal(_nextMonday, storedSlot);
    }

    /// <summary>
    /// Tests that an active subscription is not stored while the owner's email address is unverified (H5).
    /// </summary>
    [Fact]
    public async Task SetNewsAsync_Should_FailWithEmailNotVerified_When_SubscriptionIsActive()
    {
        // Arrange
        Mock<INewsletterPorts> db = new();
        NewsletterSubscriptionService sut = CreateSut(db.Object, CreateUserStore(isEmailVerified: false));

        // Act
        Result<NewsletterId> result = await sut.SetNewsAsync(CreateNews());

        // Assert
        Assert.True(result.IsFailed);
        Assert.IsType<EmailNotVerifiedError>(result.Errors.First());
        db.Verify(store => store.TrySetNewsAsync(It.IsAny<NewsletterSubscription>(), It.IsAny<int>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    /// <summary>
    /// Tests that an unverified user can prepare a paused subscription, because it never sends anything (H5).
    /// </summary>
    [Fact]
    public async Task SetNewsAsync_Should_Succeed_When_SubscriptionIsPausedAndEmailNotVerified()
    {
        // Arrange
        Mock<INewsletterPorts> db = new();
        db.Setup(store => store.TrySetNewsAsync(It.IsAny<NewsletterSubscription>(), It.IsAny<int>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(true);
        NewsletterSubscriptionService sut = CreateSut(
            db.Object, CreateUserStore(isEmailVerified: false));

        // Act
        Result<NewsletterId> result = await sut.SetNewsAsync(CreateNews(isEnabled: false));

        // Assert
        Assert.True(result.IsSuccess);
    }

    /// <summary>
    /// Tests that a missing owner is reported as not found instead of as unverified.
    /// </summary>
    [Fact]
    public async Task SetNewsAsync_Should_FailWithUserNotFound_When_OwnerDoesNotExist()
    {
        // Arrange (a mock without setup returns no user)
        NewsletterSubscriptionService sut = CreateSut(
            Mock.Of<INewsletterPorts>(), Mock.Of<IUserStore>());

        // Act
        Result<NewsletterId> result = await sut.SetNewsAsync(CreateNews());

        // Assert
        Assert.IsType<UserNotFoundError>(result.Errors.First());
    }

    /// <summary>
    /// Tests that reaching the limit is reported as its own error (H5).
    /// </summary>
    [Fact]
    public async Task SetNewsAsync_Should_FailWithLimitReached_When_StoreRejectsTheSubscription()
    {
        // Arrange
        Mock<INewsletterPorts> db = new();
        db.Setup(store => store.TrySetNewsAsync(It.IsAny<NewsletterSubscription>(), It.IsAny<int>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(false);
        NewsletterSubscriptionService sut = CreateSut(db.Object);

        // Act
        Result<NewsletterId> result = await sut.SetNewsAsync(CreateNews());

        // Assert
        Assert.True(result.IsFailed);
        SubscriptionLimitReachedError error = Assert.IsType<SubscriptionLimitReachedError>(result.Errors.First());
        Assert.Contains(NewsletterSubscription.MAX_SUBSCRIPTIONS_PER_USER.ToString(), error.Message);
    }

    /// <summary>
    /// Tests that an unverified user can neither activate a subscription nor save an active one (H5).
    /// </summary>
    [Fact]
    public async Task SetNewsEnabledAsync_Should_FailWithEmailNotVerified_When_SubscriptionIsActive()
    {
        // Arrange
        NewsletterSubscription news = CreateNews(id: 3);
        NewsletterSubscriptionService sut = CreateSut(CreateStore(news), CreateUserStore(isEmailVerified: false));

        // Act
        Result result = await sut.SetNewsEnabledAsync(news.UserId, news.Id, isEnabled: true);

        // Assert
        Assert.IsType<EmailNotVerifiedError>(Assert.Single(result.Errors));
        Assert.False(_isSaved);
    }

    /// <summary>
    /// Tests that pausing always works, even after the address changed and is unverified again (H5).
    /// </summary>
    [Fact]
    public async Task SetNewsEnabledAsync_Should_Succeed_When_PausingWithUnverifiedEmail()
    {
        // Arrange
        NewsletterSubscription news = CreateNews(id: 3);
        NewsletterSubscriptionService sut = CreateSut(CreateStore(news), CreateUserStore(isEmailVerified: false));

        // Act
        Result result = await sut.SetNewsEnabledAsync(news.UserId, news.Id, isEnabled: false);

        // Assert
        Assert.True(result.IsSuccess);
        Assert.True(_isSaved);
    }

    /// <summary>
    /// Tests that the form replaces all filters and the schedule, but only changes the state if it contains one (M7).
    /// </summary>
    [Fact]
    public async Task UpdateNewsAsync_Should_ReplaceSettings_AndOnlyChangeStateIfGiven()
    {
        // Arrange
        NewsletterSubscription news = CreateNews(isEnabled: false, id: 4);
        news.UpdateFilters(["markets"], [NewsCategory.Business], [Language.English], [Country.USA]);
        NewsletterSubscriptionService sut = CreateSut(CreateStore(news));

        // Act & Assert 1: without a state
        Assert.True((await sut.UpdateNewsAsync(news.UserId, news.Id, CreateUpdate(new TimeOnly(7, 0)))).IsSuccess);
        Assert.Equal(["climate"], news.Keywords);
        Assert.Equal([NewsCategory.Science], news.Category);
        Assert.Equal([Language.German], news.Languages);
        Assert.Equal([Country.Austria], news.Countries);
        Assert.Equal([Weekdays.Monday], news.SendOnWeekdays);
        Assert.Equal([new TimeOnly(7, 0)], news.SendAtTimes);
        Assert.False(news.IsEnabled);

        // Act & Assert 2: with a state
        Assert.True((await sut.UpdateNewsAsync(news.UserId, news.Id, CreateUpdate() with { IsEnabled = true })).IsSuccess);
        Assert.True(news.IsEnabled);
        Assert.True(_isSaved);
    }

    /// <summary>
    /// Tests that the next newsletter is only planned if there is none yet, e.g. after the schedule has changed. An overdue
    /// one stays planned, so the worker still sends it (L7).
    /// </summary>
    [Fact]
    public async Task UpdateNewsAsync_Should_PlanNextNewsletter_OnlyIfThereIsNone()
    {
        // Arrange
        DateTime overdue = _nextMonday.AddDays(-7);
        NewsletterSubscription news = CreateNews(id: 1);
        news.SetNextDigestSlot(overdue);
        NewsletterSubscriptionService sut = CreateSut(CreateStore(news));

        // Act & Assert 1: something else changes
        Result filtersChanged = await sut.UpdateNewsAsync(news.UserId, news.Id, CreateUpdate());
        Assert.True(filtersChanged.IsSuccess);
        Assert.Equal<(bool, DateTime?)>((true, overdue), (_isSaved, news.NextDigestSlotUtc));

        // Act & Assert 2: the schedule changes
        Result scheduleChanged = await sut.UpdateNewsAsync(news.UserId, news.Id, CreateUpdate(new TimeOnly(10, 0), new TimeOnly(11, 0)));
        Assert.True(scheduleChanged.IsSuccess);
        Assert.Equal(_nextMonday, news.NextDigestSlotUtc);
    }

    /// <summary>
    /// The send times mean the local time of the owner. Monday, 10:00 in New York is 15:00 UTC in winter.
    /// </summary>
    [Fact]
    public async Task UpdateNewsAsync_Should_PlanInTimeZoneOfOwner()
    {
        // Arrange
        Mock<IUserStore> users = new();
        users.Setup(store => store.GetUserByIdAsync(new UserId(1), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new UserScopeDto { UserId = 1, IsEmailVerified = true, TimeZoneId = "America/New_York" });
        NewsletterSubscription news = CreateNews(id: 1);
        NewsletterSubscriptionService sut = CreateSut(CreateStore(news), users.Object);

        // Act
        Result result = await sut.UpdateNewsAsync(news.UserId, news.Id, CreateUpdate());

        // Assert
        Assert.True(result.IsSuccess);
        Assert.Equal(new DateTime(2026, 12, 7, 15, 0, 0, DateTimeKind.Utc), news.NextDigestSlotUtc);
    }

    /// <summary>
    /// Tests that the API returns 400 for an old subscription without a schedule. Its next newsletter cannot be planned, which
    /// would otherwise be an unexpected error.
    /// </summary>
    [Fact]
    public async Task SetNewsEnabledAsync_Should_Throw_When_ScheduleIsMissing()
    {
        // Arrange
        NewsletterSubscription news = NewsletterSubscription.CreateForUser(new UserId(1));
        news.SetId(new NewsletterId(3));
        NewsletterSubscriptionService sut = CreateSut(CreateStore(news));

        // Act & Assert
        await Assert.ThrowsAsync<DomainValidationException>(() => sut.SetNewsEnabledAsync(news.UserId, news.Id, isEnabled: true));
        Assert.False(_isSaved);
    }

    /// <summary>
    /// Tests that missing subscriptions and those of other users cannot be changed or deleted. Both look the same.
    /// </summary>
    [Fact]
    public async Task ChangeAndDelete_Should_FailWithNotFound_When_StoreDoesNotFindTheSubscription()
    {
        // Arrange (a mock without setup finds nothing)
        NewsletterSubscriptionService sut = CreateSut(Mock.Of<INewsletterPorts>());

        // Act
        Result changed = await sut.SetNewsEnabledAsync(new UserId(1), new NewsletterId(5), isEnabled: true);
        Result deleted = await sut.DeleteNewsAsync(new UserId(1), new NewsletterId(5));

        // Assert
        Assert.IsType<SubscriptionNotFoundError>(Assert.Single(changed.Errors));
        Assert.IsType<SubscriptionNotFoundError>(Assert.Single(deleted.Errors));
    }

    [Fact]
    public async Task DeleteNewsAsync_Should_Succeed_When_StoreDeletesTheSubscription()
    {
        Mock<INewsletterPorts> db = new();
        db.Setup(store => store.TryDeleteNewsAsync(new UserId(4), new NewsletterId(5), It.IsAny<CancellationToken>())).ReturnsAsync(true);

        Result result = await CreateSut(db.Object).DeleteNewsAsync(new UserId(4), new NewsletterId(5));

        Assert.True(result.IsSuccess);
    }

    [Theory]
    [InlineData(0, 1)]
    [InlineData(1, 0)]
    [InlineData(-2, 5)]
    public async Task GetNewsByIdAsync_Should_Fail_WhenIdentifiersNonPositive(int userId, int newsId)
    {
        Mock<INewsletterPorts> db = new();

        Result<NewsletterSubscription> result = await CreateSut(db.Object).GetNewsByIdAsync(new UserId(userId), new NewsletterId(newsId));

        Assert.True(result.IsFailed);
        db.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task GetNewsByIdAsync_Should_ReturnSubscription()
    {
        NewsletterSubscription news = CreateNews(id: 1);
        Mock<INewsletterPorts> db = new();
        db.Setup(store => store.GetNewsByIdAsync(news.UserId, news.Id, It.IsAny<CancellationToken>())).ReturnsAsync(news);

        Result<NewsletterSubscription> result = await CreateSut(db.Object).GetNewsByIdAsync(news.UserId, news.Id);

        Assert.Same(news, result.Value);
    }

    /// <summary>
    /// Tests which lists are possible. A cursor (<c>afterId</c>) needs ascending IDs.
    /// </summary>
    [Theory]
    [InlineData(1, 1, 1, null, true, true)]
    [InlineData(1, 1, 1, 0, false, true)]
    [InlineData(0, 1, 1, null, false, false)]
    [InlineData(1, 0, 1, null, false, false)]
    [InlineData(1, 1, 0, null, false, false)]
    [InlineData(1, 1, 1, 0, true, false)]
    public async Task GetNewsListAsync_Should_CheckQuery(
        int userId, int page, int pageSize, int? afterId, bool sortDescending, bool isValid)
    {
        NewsletterSubscriptionListQueryDto query = new(userId, page, pageSize, afterId, sortDescending, Search: null, Category: null);
        Mock<INewsletterPorts> db = new();

        Result<NewsletterSubscriptionListResultDto> result = await CreateSut(db.Object).GetNewsListAsync(query);

        Assert.Equal(isValid, result.IsSuccess);
        db.Verify(store => store.GetNewsListAsync(query, It.IsAny<CancellationToken>()), Times.Exactly(isValid ? 1 : 0));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-7)]
    public async Task DeleteAllNewsByUserAsync_Should_Fail_WhenUserIdNonPositive(int invalidUserId)
    {
        NewsletterSubscriptionService sut = CreateSut(Mock.Of<INewsletterPorts>());

        Result<int> result = await sut.DeleteAllNewsByUserAsync(new UserId(invalidUserId));

        Assert.True(result.IsFailed);
    }
}

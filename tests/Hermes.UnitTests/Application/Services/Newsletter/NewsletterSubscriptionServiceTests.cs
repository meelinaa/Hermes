using Hermes.Application.DTOs.NewsArticle;
using Hermes.Application.Ports.Outbound.External;
using FluentResults;
using Hermes.Application.DTOs.NewsletterSubscription;
using Hermes.Application.DTOs.User;
using Hermes.Application.Errors;
using Hermes.Application.Options.Newsletter;
using Hermes.Application.Services.Newsletter;
using Hermes.Domain.Entities;
using Hermes.Domain.Enums;
using Hermes.Domain.ValueObjects;
using Microsoft.Extensions.Options;
using Moq;
using Xunit;
using Hermes.Application.Ports.Outbound.Persistence;
using Hermes.Application.Ports.Outbound.Messaging;

namespace Hermes.UnitTests.Application.Services.Newsletter;

public sealed class NewsletterSubscriptionServiceTests
{
    private static readonly IOptions<NewsletterOptions> _defaultNewsletterOpts = Options.Create(new NewsletterOptions());

    /// <summary>
    /// Creates the service. By default, the subscription owner is verified and the news API supports all filters.
    /// </summary>
    private static NewsletterSubscriptionService CreateSut(
        INewsletterSubscriptionRepository db,
        INewsletterSchedulerJobService scheduler,
        IUserStore? users = null,
        NewsQuerySupport support = NewsQuerySupport.Supported) =>
        new(
            db,
            users ?? CreateUserStore(isEmailVerified: true),
            scheduler,
            Mock.Of<INewsArticleProvider>(provider => provider.GetSupport(It.IsAny<NewsArticleQueryDto>()) == support),
            _defaultNewsletterOpts,
            TimeProvider.System);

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
        Mock<INewsletterSubscriptionRepository> db = new();
        NewsletterSubscriptionService sut = CreateSut(db.Object, Mock.Of<INewsletterSchedulerJobService>(), support: support);

        // Act & Assert 1: active
        Assert.IsType(expectedError, Assert.Single((await sut.SetNewsAsync(CreateNews())).Errors));
        Assert.IsType(expectedError, Assert.Single((await sut.UpdateNewsAsync(CreateNews(id: 5))).Errors));
        db.VerifyNoOtherCalls();

        // Act & Assert 2: paused
        NewsletterSubscription paused = CreateNews(isEnabled: false, id: 5);
        Assert.True((await sut.UpdateNewsAsync(paused)).IsSuccess);
        db.Verify(store => store.UpdateNewsAsync(paused, It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task SetNewsAsync_Should_Fail_WhenNewsNull()
    {
        Mock<INewsletterSchedulerJobService> scheduler = new();
        NewsletterSubscriptionService sut = CreateSut(Mock.Of<INewsletterSubscriptionRepository>(), scheduler.Object);

        Result<NewsletterId> result = await sut.SetNewsAsync(null!);

        Assert.True(result.IsFailed);
        scheduler.Verify(s => s.RequestRunAfterNewsMutation(), Times.Never);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-4)]
    public async Task SetNewsAsync_Should_Fail_WhenOwningUserIdNonPositive(int invalidUserId)
    {
        NewsletterSubscriptionService sut = CreateSut(Mock.Of<INewsletterSubscriptionRepository>(), Mock.Of<INewsletterSchedulerJobService>());
        NewsletterSubscription news = NewsletterSubscription.CreateForUser(new UserId(1));
        news.SetUserId(new UserId(invalidUserId));
        news.AssignDigestSchedule(Hermes.Domain.ValueObjects.ScheduleWindow.EnsureForDigestScheduling([Weekdays.Monday], [new TimeOnly(10, 0)]));

        Result<NewsletterId> result = await sut.SetNewsAsync(news);

        Assert.True(result.IsFailed);
    }

    [Fact]
    public async Task SetNewsAsync_Should_ReturnPersistedId_AfterRepositoryAssignsKey()
    {
        NewsletterSubscription news = NewsletterSubscription.CreateForUser(new UserId(1));
        news.AssignDigestSchedule(Hermes.Domain.ValueObjects.ScheduleWindow.EnsureForDigestScheduling([Weekdays.Monday], [new TimeOnly(10, 0)]));
        Mock<INewsletterSubscriptionRepository> db = new();
        db.Setup(repository => repository.TrySetNewsAsync(It.IsAny<NewsletterSubscription>(), It.IsAny<int>(), It.IsAny<CancellationToken>()))
            .Callback<NewsletterSubscription, int, CancellationToken>((n, _, _) => n.SetId(new NewsletterId(55)))
            .ReturnsAsync(true);
        db.Setup(dataStore => dataStore.AdvanceNextDigestSlotAsync(
                It.IsAny<NewsletterId>(), It.IsAny<UserId>(), It.IsAny<TimeZoneInfo>(), It.IsAny<DateTime>(),
                It.IsAny<CancellationToken>()))
            .Returns(ValueTask.CompletedTask);

        Mock<INewsletterSchedulerJobService> scheduler = new();
        NewsletterSubscriptionService sut = CreateSut(db.Object, scheduler.Object);

        Result<NewsletterId> result = await sut.SetNewsAsync(news);

        Assert.True(result.IsSuccess);
        Assert.Equal(55, result.Value.Value);
        scheduler.Verify(s => s.RequestRunAfterNewsMutation(), Times.Once);
        db.Verify(
            dataStore => dataStore.TrySetNewsAsync(news, NewsletterSubscription.MAX_SUBSCRIPTIONS_PER_USER, It.IsAny<CancellationToken>()),
            Times.Once);
        db.Verify(
            dataStore => dataStore.AdvanceNextDigestSlotAsync(
                new NewsletterId(55),
                new UserId(1),
                It.IsAny<TimeZoneInfo>(),
                It.IsAny<DateTime>(),
                It.IsAny<CancellationToken>()),
            Times.Once);
    }

    /// <summary>
    /// Tests that an active subscription is not stored while the owner's email address is unverified (H5).
    /// </summary>
    [Fact]
    public async Task SetNewsAsync_Should_FailWithEmailNotVerified_When_SubscriptionIsActive()
    {
        // Arrange
        Mock<INewsletterSubscriptionRepository> db = new();
        Mock<INewsletterSchedulerJobService> scheduler = new();
        NewsletterSubscriptionService sut = CreateSut(db.Object, scheduler.Object, CreateUserStore(isEmailVerified: false));

        // Act
        Result<NewsletterId> result = await sut.SetNewsAsync(CreateNews());

        // Assert
        Assert.True(result.IsFailed);
        Assert.IsType<EmailNotVerifiedError>(result.Errors.First());
        db.Verify(store => store.TrySetNewsAsync(It.IsAny<NewsletterSubscription>(), It.IsAny<int>(), It.IsAny<CancellationToken>()), Times.Never);
        scheduler.Verify(s => s.RequestRunAfterNewsMutation(), Times.Never);
    }

    /// <summary>
    /// Tests that an unverified user can prepare a paused subscription, because it never sends anything (H5).
    /// </summary>
    [Fact]
    public async Task SetNewsAsync_Should_Succeed_When_SubscriptionIsPausedAndEmailNotVerified()
    {
        // Arrange
        Mock<INewsletterSubscriptionRepository> db = new();
        db.Setup(store => store.TrySetNewsAsync(It.IsAny<NewsletterSubscription>(), It.IsAny<int>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(true);
        NewsletterSubscriptionService sut = CreateSut(
            db.Object, Mock.Of<INewsletterSchedulerJobService>(), CreateUserStore(isEmailVerified: false));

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
            Mock.Of<INewsletterSubscriptionRepository>(), Mock.Of<INewsletterSchedulerJobService>(), Mock.Of<IUserStore>());

        // Act
        Result<NewsletterId> result = await sut.SetNewsAsync(CreateNews());

        // Assert
        Assert.IsType<UserNotFoundError>(result.Errors.First());
    }

    /// <summary>
    /// Tests that reaching the limit is reported as its own error and has no side effects (H5).
    /// </summary>
    [Fact]
    public async Task SetNewsAsync_Should_FailWithLimitReached_When_StoreRejectsTheSubscription()
    {
        // Arrange
        Mock<INewsletterSubscriptionRepository> db = new();
        db.Setup(store => store.TrySetNewsAsync(It.IsAny<NewsletterSubscription>(), It.IsAny<int>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(false);
        Mock<INewsletterSchedulerJobService> scheduler = new();
        NewsletterSubscriptionService sut = CreateSut(db.Object, scheduler.Object);

        // Act
        Result<NewsletterId> result = await sut.SetNewsAsync(CreateNews());

        // Assert
        Assert.True(result.IsFailed);
        SubscriptionLimitReachedError error = Assert.IsType<SubscriptionLimitReachedError>(result.Errors.First());
        Assert.Contains(NewsletterSubscription.MAX_SUBSCRIPTIONS_PER_USER.ToString(), error.Message);
        db.Verify(
            store => store.AdvanceNextDigestSlotAsync(
                It.IsAny<NewsletterId>(), It.IsAny<UserId>(), It.IsAny<TimeZoneInfo>(), It.IsAny<DateTime>(), It.IsAny<CancellationToken>()),
            Times.Never);
        scheduler.Verify(s => s.RequestRunAfterNewsMutation(), Times.Never);
    }

    /// <summary>
    /// Tests that an unverified user can neither activate a subscription nor save an active one (H5).
    /// </summary>
    [Fact]
    public async Task UpdateNewsAsync_Should_FailWithEmailNotVerified_When_SubscriptionIsActive()
    {
        // Arrange
        Mock<INewsletterSubscriptionRepository> db = new();
        NewsletterSubscriptionService sut = CreateSut(
            db.Object, Mock.Of<INewsletterSchedulerJobService>(), CreateUserStore(isEmailVerified: false));

        // Act
        Result result = await sut.UpdateNewsAsync(CreateNews(id: 3));

        // Assert
        Assert.IsType<EmailNotVerifiedError>(result.Errors.First());
        db.Verify(store => store.UpdateNewsAsync(It.IsAny<NewsletterSubscription>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    /// <summary>
    /// Tests that pausing always works, even after the address changed and is unverified again (H5).
    /// </summary>
    [Fact]
    public async Task UpdateNewsAsync_Should_Succeed_When_PausingWithUnverifiedEmail()
    {
        // Arrange
        Mock<INewsletterSubscriptionRepository> db = new();
        NewsletterSubscriptionService sut = CreateSut(
            db.Object, Mock.Of<INewsletterSchedulerJobService>(), CreateUserStore(isEmailVerified: false));
        NewsletterSubscription paused = CreateNews(isEnabled: false, id: 3);

        // Act
        Result result = await sut.UpdateNewsAsync(paused);

        // Assert
        Assert.True(result.IsSuccess);
        db.Verify(store => store.UpdateNewsAsync(paused, It.IsAny<CancellationToken>()), Times.Once);
    }

    [Theory]
    [InlineData(0, 1)]
    [InlineData(1, 0)]
    [InlineData(-2, 5)]
    public async Task GetNewsByIdAsync_Should_Fail_WhenIdentifiersNonPositive(int userId, int newsId)
    {
        NewsletterSubscriptionService sut = CreateSut(Mock.Of<INewsletterSubscriptionRepository>(), Mock.Of<INewsletterSchedulerJobService>());

        Result<NewsletterSubscription> result = await sut.GetNewsByIdAsync(new UserId(userId), new NewsletterId(newsId));

        Assert.True(result.IsFailed);
    }

    [Fact]
    public async Task DeleteNewsAsync_Should_RemoveFromStore_WithoutAdvancingDigestSlot()
    {
        Mock<INewsletterSubscriptionRepository> db = new();
        NewsletterSubscription news = NewsletterSubscription.CreateForUser(new UserId(4));
        news.AssignDigestSchedule(Hermes.Domain.ValueObjects.ScheduleWindow.EnsureForDigestScheduling([Weekdays.Tuesday], [new TimeOnly(8, 0)]));
        db.Setup(dataStore => dataStore.DeleteNewsAsync(news, It.IsAny<CancellationToken>())).Returns(ValueTask.CompletedTask);

        Mock<INewsletterSchedulerJobService> scheduler = new();
        NewsletterSubscriptionService sut = CreateSut(db.Object, scheduler.Object);

        Result result = await sut.DeleteNewsAsync(news);

        Assert.True(result.IsSuccess);
        scheduler.Verify(s => s.RequestRunAfterNewsMutation(), Times.Once);
        db.Verify(dataStore => dataStore.DeleteNewsAsync(news, It.IsAny<CancellationToken>()), Times.Once);
        db.Verify(
            dataStore => dataStore.AdvanceNextDigestSlotAsync(
                It.IsAny<NewsletterId>(),
                It.IsAny<UserId>(),
                It.IsAny<TimeZoneInfo>(),
                It.IsAny<DateTime>(),
                It.IsAny<CancellationToken>()),
            Times.Never);
    }

    [Fact]
    public async Task UpdateNewsAsync_Should_AdvanceDigestSlot_AfterPersist()
    {
        NewsletterSubscription news = NewsletterSubscription.CreateForUser(new UserId(1));
        news.SetId(new NewsletterId(1));
        news.AssignDigestSchedule(Hermes.Domain.ValueObjects.ScheduleWindow.EnsureForDigestScheduling([Weekdays.Monday], [new TimeOnly(10, 0)]));
        Mock<INewsletterSubscriptionRepository> db = new();
        db.Setup(dataStore => dataStore.UpdateNewsAsync(It.IsAny<NewsletterSubscription>(), It.IsAny<CancellationToken>()))
            .Returns(ValueTask.CompletedTask);
        db.Setup(dataStore => dataStore.AdvanceNextDigestSlotAsync(
                It.IsAny<NewsletterId>(),
                It.IsAny<UserId>(),
                It.IsAny<TimeZoneInfo>(),
                It.IsAny<DateTime>(),
                It.IsAny<CancellationToken>()))
            .Returns(ValueTask.CompletedTask);

        Mock<INewsletterSchedulerJobService> scheduler = new();
        NewsletterSubscriptionService sut = CreateSut(db.Object, scheduler.Object);

        Result result = await sut.UpdateNewsAsync(news);

        Assert.True(result.IsSuccess);
        scheduler.Verify(s => s.RequestRunAfterNewsMutation(), Times.Once);
        db.Verify(dataStore => dataStore.AdvanceNextDigestSlotAsync(
            new NewsletterId(1),
            new UserId(1),
            It.IsAny<TimeZoneInfo>(),
            It.IsAny<DateTime>(),
            It.IsAny<CancellationToken>()), Times.Once);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-99)]
    public async Task GetNewsListAsync_Should_Fail_WhenUserIdNonPositive(int invalidUserId)
    {
        NewsletterSubscriptionService sut = CreateSut(Mock.Of<INewsletterSubscriptionRepository>(), Mock.Of<INewsletterSchedulerJobService>());
        NewsletterSubscriptionListQueryDto query = new(invalidUserId, 1, 10, AfterId: null, SortDescending: false, Search: null, Category: null);

        Result<NewsletterSubscriptionListResultDto> result = await sut.GetNewsListAsync(query);

        Assert.True(result.IsFailed);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-7)]
    public async Task DeleteAllNewsByUserAsync_Should_Fail_WhenUserIdNonPositive(int invalidUserId)
    {
        NewsletterSubscriptionService sut = CreateSut(Mock.Of<INewsletterSubscriptionRepository>(), Mock.Of<INewsletterSchedulerJobService>());

        Result<int> result = await sut.DeleteAllNewsByUserAsync(new UserId(invalidUserId));

        Assert.True(result.IsFailed);
    }

    [Fact]
    public async Task UpdateNewsAsync_Should_Fail_WhenNewsNull()
    {
        NewsletterSubscriptionService sut = CreateSut(Mock.Of<INewsletterSubscriptionRepository>(), Mock.Of<INewsletterSchedulerJobService>());

        Result result = await sut.UpdateNewsAsync(null!);

        Assert.True(result.IsFailed);
    }

    [Fact]
    public async Task DeleteNewsAsync_Should_Fail_WhenNewsNull()
    {
        NewsletterSubscriptionService sut = CreateSut(Mock.Of<INewsletterSubscriptionRepository>(), Mock.Of<INewsletterSchedulerJobService>());

        Result result = await sut.DeleteNewsAsync(null!);

        Assert.True(result.IsFailed);
    }
}

using FluentResults;
using Hermes.Application.DTOs.Email;
using Hermes.Application.DTOs.NewsArticle;
using Hermes.Application.DTOs.NewsletterSubscription;
using Hermes.Application.DTOs.User;
using Hermes.Application.Errors;
using Hermes.Application.Options.Newsletter;
using Hermes.Application.Ports.Inbound;
using Hermes.Application.Ports.Outbound.Persistence;
using Hermes.Application.Services.Newsletter;
using Hermes.Domain.Entities;
using Hermes.Domain.Enums;
using Hermes.Domain.ValueObjects;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using Moq;
using Xunit;

namespace Hermes.UnitTests.Application.Services.Newsletter;

/// <summary>
/// The delivery history and the preview of a newsletter (<see cref="NewsletterActivityService"/>).
/// </summary>
public sealed class NewsletterActivityServiceTests
{
    private static readonly UserId _user = new(7);
    private static readonly NewsletterId _newsletter = new(3);

    private readonly Mock<INewsletterSubscriptionStore> _subscriptions = new();
    private readonly Mock<IUserStore> _users = new();
    private readonly Mock<INotificationLogRepository> _logs = new();
    private readonly Mock<IArticleFetchingService> _articles = new();

    /// <summary>Monday, 7 December 2026, 23:30 UTC, which is already Tuesday in Berlin.</summary>
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 7, 23, 30, 0, TimeSpan.Zero));

    public NewsletterActivityServiceTests()
    {
        NewsletterSubscription newsletter = NewsletterSubscription.CreateForUser(_user);
        newsletter.UpdateFilters(["klima"], null, null, null);
        newsletter.SetId(_newsletter);
        _subscriptions.Setup(store => store.GetNewsByIdAsync(_user, _newsletter, It.IsAny<CancellationToken>())).ReturnsAsync(newsletter);
    }

    private NewsletterActivityService CreateSut() => new(
        _subscriptions.Object,
        _users.Object,
        _logs.Object,
        _articles.Object,
        Options.Create(new NewsletterOptions { TimeZoneId = "Europe/Berlin" }),
        _time);

    [Fact]
    public async Task GetDeliveriesAsync_Should_Fail_When_NewsletterBelongsToNobodyElse()
    {
        // Act
        Result<PagedNewsletterDeliveryListResponseDto> result = await CreateSut().GetDeliveriesAsync(_user, new NewsletterId(4), 1, 10);

        // Assert
        Assert.IsType<SubscriptionNotFoundError>(Assert.Single(result.Errors));
        _logs.VerifyNoOtherCalls();
    }

    /// <summary>
    /// The service asks for one more than fits on the page, so it knows whether there is another page. Times leave in UTC,
    /// so clients convert them correctly.
    /// </summary>
    [Fact]
    public async Task GetDeliveriesAsync_Should_ReturnPage_InUtc()
    {
        // Arrange
        DateTime slot = new(2026, 12, 7, 7, 0, 0, DateTimeKind.Unspecified);
        NotificationLog sent = NotificationLog.Create(_user, DeliveryChannel.Email, slot, _newsletter, slot);
        sent.MarkAsFailed("smtp timeout");
        sent.ReopenForRetry(slot);
        sent.MarkAsSent(new DateTime(2026, 12, 7, 7, 0, 12, DateTimeKind.Unspecified));
        NotificationLog skipped = NotificationLog.Create(_user, DeliveryChannel.Email, slot.AddDays(-1), _newsletter, slot.AddDays(-1));
        skipped.MarkAsSkipped();
        NotificationLog withoutSlot = NotificationLog.Create(_user, DeliveryChannel.Email, null, _newsletter, slot.AddDays(-2));
        _logs.Setup(logs => logs.GetNewsletterDeliveriesAsync(_user, _newsletter, 2, 3, It.IsAny<CancellationToken>()))
            .ReturnsAsync([sent, skipped, withoutSlot]);

        // Act
        Result<PagedNewsletterDeliveryListResponseDto> result = await CreateSut().GetDeliveriesAsync(_user, _newsletter, page: 2, pageSize: 2);

        // Assert
        PagedNewsletterDeliveryListResponseDto page = result.Value;
        Assert.Equal((2, 2, true), (page.Page, page.PageSize, page.HasNextPage));
        Assert.Equal(
            [
                new NewsletterDeliveryResponseDto(
                    new DateTime(2026, 12, 7, 7, 0, 0, DateTimeKind.Utc), new DateTime(2026, 12, 7, 7, 0, 12, DateTimeKind.Utc), NotificationStatus.Sent, 1),
                new NewsletterDeliveryResponseDto(new DateTime(2026, 12, 6, 7, 0, 0, DateTimeKind.Utc), null, NotificationStatus.Skipped, 0),
            ],
            page.Items);
        Assert.All(page.Items, item => Assert.Equal(DateTimeKind.Utc, item.ScheduledAtUtc.Kind));
        Assert.Equal(DateTimeKind.Utc, page.Items[0].SentAtUtc!.Value.Kind);
    }

    [Fact]
    public async Task GetDeliveriesAsync_Should_UseCreationTime_When_ThereIsNoSlot()
    {
        // Arrange
        DateTime created = new(2026, 12, 5, 9, 15, 0);
        _logs.Setup(logs => logs.GetNewsletterDeliveriesAsync(_user, _newsletter, 0, 11, It.IsAny<CancellationToken>()))
            .ReturnsAsync([NotificationLog.Create(_user, DeliveryChannel.Email, null, _newsletter, created)]);

        // Act
        Result<PagedNewsletterDeliveryListResponseDto> result = await CreateSut().GetDeliveriesAsync(_user, _newsletter, 1, 10);

        // Assert
        NewsletterDeliveryResponseDto delivery = Assert.Single(result.Value.Items);
        Assert.Equal(DateTime.SpecifyKind(created, DateTimeKind.Utc), delivery.ScheduledAtUtc);
        Assert.Equal(NotificationStatus.Pending, delivery.Status);
        Assert.False(result.Value.HasNextPage);
    }

    /// <summary>
    /// If the last page is exactly full, there is no next one. Otherwise, the app would offer to load an empty page.
    /// </summary>
    [Fact]
    public async Task GetDeliveriesAsync_Should_HaveNoNextPage_When_LastPageIsFull()
    {
        // Arrange
        DateTime slot = new(2026, 12, 7, 7, 0, 0);
        _logs.Setup(logs => logs.GetNewsletterDeliveriesAsync(_user, _newsletter, 0, 3, It.IsAny<CancellationToken>()))
            .ReturnsAsync(
            [
                NotificationLog.Create(_user, DeliveryChannel.Email, slot, _newsletter, slot),
                NotificationLog.Create(_user, DeliveryChannel.Email, slot.AddDays(-1), _newsletter, slot.AddDays(-1)),
            ]);

        // Act
        Result<PagedNewsletterDeliveryListResponseDto> result = await CreateSut().GetDeliveriesAsync(_user, _newsletter, page: 1, pageSize: 2);

        // Assert
        Assert.Equal(2, result.Value.Items.Count);
        Assert.False(result.Value.HasNextPage);
    }

    /// <summary>
    /// Pages beyond the largest number would make the database skip more than it can.
    /// </summary>
    [Fact]
    public async Task GetDeliveriesAsync_Should_ReturnEmptyPage_When_PageIsTooFarAway()
    {
        // Act
        Result<PagedNewsletterDeliveryListResponseDto> result = await CreateSut().GetDeliveriesAsync(_user, _newsletter, int.MaxValue, 50);

        // Assert
        Assert.Empty(result.Value.Items);
        Assert.False(result.Value.HasNextPage);
        _logs.VerifyNoOtherCalls();
    }

    [Theory]
    [InlineData(0, 10)]
    [InlineData(1, 0)]
    public async Task GetDeliveriesAsync_Should_Throw_When_PageIsInvalid(int page, int pageSize) =>
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => CreateSut().GetDeliveriesAsync(_user, _newsletter, page, pageSize));

    [Fact]
    public async Task GetPreviewAsync_Should_Fail_When_NewsletterBelongsToNobodyElse()
    {
        // Act
        Result<NewsletterPreviewResponseDto> result = await CreateSut().GetPreviewAsync(_user, new NewsletterId(4));

        // Assert
        Assert.IsType<SubscriptionNotFoundError>(Assert.Single(result.Errors));
        _articles.VerifyNoOtherCalls();
    }

    /// <summary>
    /// The preview chooses the articles like the mail: without duplicates, at most five, with shortened texts. The subject has
    /// the date in the time zone of the newsletters.
    /// </summary>
    [Fact]
    public async Task GetPreviewAsync_Should_ChooseArticlesLikeTheMail()
    {
        // Arrange
        List<NewsArticle> found =
        [
            new("1", "https://news.test/a?utm_source=x", "Erster Artikel", new string('x', 200), ["science"], "https://img.test/1.jpg"),
            new("2", "https://news.test/a", "Derselbe Artikel noch einmal", "Doppelt", ["science"], null),
            .. Enumerable.Range(3, 6).Select(number => new NewsArticle(
                number.ToString(System.Globalization.CultureInfo.InvariantCulture), $"https://news.test/{number}", $"Artikel {number}", "Text", null, null)),
        ];
        _articles.Setup(articles => articles.FetchNewsletterPreviewArticlesAsync(_user, It.Is<NewsletterSubscription>(n => n.Id == _newsletter), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result.Ok<IReadOnlyList<NewsArticle>>(found));

        // Act
        Result<NewsletterPreviewResponseDto> result = await CreateSut().GetPreviewAsync(_user, _newsletter);

        // Assert
        NewsletterPreviewResponseDto preview = result.Value;
        Assert.Equal("Hermes Newsletter (#3) — 08.12.2026", preview.Subject);
        Assert.Equal(["Erster Artikel", "Artikel 3", "Artikel 4", "Artikel 5", "Artikel 6"], preview.Articles.Select(article => article.Title));
        Assert.Equal(new string('x', 147) + "...", preview.Articles[0].Content);
        Assert.Equal(("science", "https://img.test/1.jpg", "News", ""),
            (preview.Articles[0].Category, preview.Articles[0].ImageUrl, preview.Articles[1].Category, preview.Articles[1].ImageUrl));
    }

    /// <summary>
    /// The date in the subject is in the time zone of the owner. At 23:30 UTC, it is still Monday in New York.
    /// </summary>
    [Fact]
    public async Task GetPreviewAsync_Should_UseTimeZoneOfOwner()
    {
        // Arrange
        _users.Setup(store => store.GetUserByIdAsync(_user, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new UserScopeDto { UserId = _user.Value, TimeZoneId = "America/New_York" });
        _articles.Setup(articles => articles.FetchNewsletterPreviewArticlesAsync(_user, It.IsAny<NewsletterSubscription>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result.Ok<IReadOnlyList<NewsArticle>>([new NewsArticle("1", "https://news.test/1", "Titel", "Text", null, null)]));

        // Act
        Result<NewsletterPreviewResponseDto> result = await CreateSut().GetPreviewAsync(_user, _newsletter);

        // Assert
        Assert.Equal("Hermes Newsletter (#3) — 07.12.2026", result.Value.Subject);
    }

    [Fact]
    public async Task GetPreviewAsync_Should_MarkMadeUpArticles()
    {
        // Arrange
        _articles.Setup(articles => articles.FetchNewsletterPreviewArticlesAsync(_user, It.IsAny<NewsletterSubscription>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result.Ok<IReadOnlyList<NewsArticle>>([new NewsArticle(null, null, "Erfunden", "Demo", ["science"], null, IsDemo: true)]));

        // Act
        Result<NewsletterPreviewResponseDto> result = await CreateSut().GetPreviewAsync(_user, _newsletter);

        // Assert
        Assert.StartsWith("[Demo] Hermes Newsletter (#3)", result.Value.Subject);
        Assert.Equal("Demo", Assert.Single(result.Value.Articles).Category);
    }

    /// <summary>
    /// Without articles, no mail would be sent. The preview says so with an empty list.
    /// </summary>
    [Fact]
    public async Task GetPreviewAsync_Should_ReturnNoArticles_When_NothingMatches()
    {
        // Arrange
        _articles.Setup(articles => articles.FetchNewsletterPreviewArticlesAsync(_user, It.IsAny<NewsletterSubscription>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result.Ok<IReadOnlyList<NewsArticle>>([]));

        // Act
        Result<NewsletterPreviewResponseDto> result = await CreateSut().GetPreviewAsync(_user, _newsletter);

        // Assert
        Assert.Empty(result.Value.Articles);
    }

    [Fact]
    public async Task GetPreviewAsync_Should_PassOnErrorsOfTheSearch()
    {
        // Arrange
        NewsPreviewLimitReachedError limit = new(TimeSpan.FromHours(2));
        _articles.Setup(articles => articles.FetchNewsletterPreviewArticlesAsync(_user, It.IsAny<NewsletterSubscription>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result.Fail<IReadOnlyList<NewsArticle>>(limit));

        // Act
        Result<NewsletterPreviewResponseDto> result = await CreateSut().GetPreviewAsync(_user, _newsletter);

        // Assert
        Assert.Same(limit, Assert.Single(result.Errors));
    }
}

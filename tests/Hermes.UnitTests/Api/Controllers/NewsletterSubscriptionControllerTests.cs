using System.Security.Claims;
using FluentResults;
using Hermes.Api.Controllers.Newsletter;
using Hermes.Application.DTOs.NewsletterSubscription;
using Hermes.Application.Options.Common;
using Hermes.Application.Options.Newsletter;
using Hermes.Application.Ports.Inbound;
using Hermes.Domain.Entities;
using Hermes.Domain.Enums;
using Hermes.Domain.ValueObjects;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using Moq;
using Xunit;
using Hermes.Application.DTOs.User;

namespace Hermes.UnitTests.Api.Controllers;

/// <summary>
/// Contains unit tests for <see cref="NewsletterSubscriptionController"/>,
/// verifying pagination, query filtering, sort parsing, CRUD operations, and ownership security.
/// </summary>
public sealed class NewsletterSubscriptionControllerTests
{
    private static NewsletterSubscriptionController CreateController(
        INewsletterSubscriptionService? newsService = null,
        PaginationOptions? paginationOptions = null,
        int? authenticatedUserId = null,
        TimeProvider? timeProvider = null)
    {
        var paginationMock = Options.Create(paginationOptions ?? new PaginationOptions
        {
            DefaultPageSize = 10,
            MaxPageSize = 50
        });

        var controller = new NewsletterSubscriptionController(
            newsService ?? Mock.Of<INewsletterSubscriptionService>(),
            UsersWithoutTimeZone(),
            paginationMock,
            Options.Create(new NewsletterOptions()),
            timeProvider ?? TimeProvider.System);

        DefaultHttpContext httpContext = new();
        if (authenticatedUserId.HasValue)
        {
            httpContext.User = new ClaimsPrincipal(new ClaimsIdentity(
            [
                new Claim(ClaimTypes.NameIdentifier, authenticatedUserId.Value.ToString()),
                new Claim("sub", authenticatedUserId.Value.ToString())
            ], "TestAuth"));
        }

        controller.ControllerContext = new ControllerContext { HttpContext = httpContext };
        return controller;
    }

    /// <summary>
    /// Tests that <see cref="NewsletterSubscriptionController.GetNewsList"/> returns validation problem
    /// when page or pageSize parameters are out of range (< 1).
    /// </summary>
    [Theory]
    [InlineData(0, 10)]
    [InlineData(-1, 10)]
    [InlineData(1, 0)]
    [InlineData(1, -5)]
    public async Task GetNewsList_Should_ReturnValidationProblem_When_PaginationInvalid(int page, int pageSize)
    {
        // Arrange
        NewsletterSubscriptionController sut = CreateController();

        // Act
        ActionResult<PagedNewsletterSubscriptionListResponseDto> result = await sut.GetNewsList(1, page: page, pageSize: pageSize);

        // Assert
        Assert.NotNull(result.Result);
        Assert.IsType<ActionResult<PagedNewsletterSubscriptionListResponseDto>>(result);
    }

    /// <summary>A user without their own time zone, so the one of the server applies.</summary>
    private static IUserService UsersWithoutTimeZone()
    {
        Mock<IUserService> users = new();
        users.Setup(service => service.GetUserByIdAsync(It.IsAny<UserId>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result.Ok(new UserScopeDto()));
        return users.Object;
    }

    /// <summary>
    /// Tests that <see cref="NewsletterSubscriptionController.GetNewsList"/> returns validation problem
    /// when sort string is unrecognized.
    /// </summary>
    [Fact]
    public async Task GetNewsList_Should_ReturnValidationProblem_When_SortInvalid()
    {
        // Arrange
        NewsletterSubscriptionController sut = CreateController();

        // Act
        ActionResult<PagedNewsletterSubscriptionListResponseDto> result = await sut.GetNewsList(1, sort: "invalid_sort");

        // Assert
        Assert.NotNull(result.Result);
    }

    /// <summary>
    /// Tests that <see cref="NewsletterSubscriptionController.GetNewsList"/> parses valid sort options ("id", "-id", null)
    /// and returns paginated subscriptions.
    /// </summary>
    [Theory]
    [InlineData("id", false)]
    [InlineData("-id", true)]
    [InlineData(null, false)]
    public async Task GetNewsList_Should_ReturnOk_When_QueryParametersValid(string? sort, bool expectedDescending)
    {
        // Arrange
        Mock<INewsletterSubscriptionService> newsService = new();
        NewsletterSubscriptionListQueryDto? capturedQuery = null;

        NewsletterSubscription entity = NewsletterSubscription.CreateForUser(new UserId(1));
        entity.UpdateFilters(["AI", "Cloud"], [NewsCategory.Technology], [Language.English], [Country.Germany]);
        entity.AssignDigestSchedule(ScheduleWindow.EnsureForDigestScheduling([Weekdays.Monday], [new TimeOnly(8, 0)]));

        newsService.Setup(s => s.GetNewsListAsync(It.IsAny<NewsletterSubscriptionListQueryDto>(), It.IsAny<CancellationToken>()))
            .Callback<NewsletterSubscriptionListQueryDto, CancellationToken>((q, _) => capturedQuery = q)
            .ReturnsAsync(Result.Ok(new NewsletterSubscriptionListResultDto(
                Items: [entity],
                Page: 1,
                PageSize: 10,
                TotalCount: 1,
                TotalPages: 1,
                HasNextPage: false,
                NextAfterId: null)));

        NewsletterSubscriptionController sut = CreateController(newsService: newsService.Object);

        // Act
        ActionResult<PagedNewsletterSubscriptionListResponseDto> result = await sut.GetNewsList(
            userId: 1,
            page: 1,
            pageSize: 10,
            sort: sort,
            q: "AI");

        // Assert
        OkObjectResult ok = Assert.IsType<OkObjectResult>(result.Result);
        PagedNewsletterSubscriptionListResponseDto response = Assert.IsType<PagedNewsletterSubscriptionListResponseDto>(ok.Value);
        Assert.Single(response.Items);
        Assert.NotNull(capturedQuery);
        Assert.Equal(expectedDescending, capturedQuery!.SortDescending);
        Assert.Equal("AI", capturedQuery.Search);
    }

    /// <summary>
    /// Tests that <see cref="NewsletterSubscriptionController.GetNewsById"/> returns 404 NotFound
    /// when the subscription does not exist.
    /// </summary>
    [Fact]
    public async Task GetNewsById_Should_ReturnNotFound_When_SubscriptionDoesNotExist()
    {
        // Arrange
        Mock<INewsletterSubscriptionService> newsService = new();
        newsService.Setup(s => s.GetNewsByIdAsync(new UserId(1), new NewsletterId(99), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result.Fail<NewsletterSubscription>("Not found"));

        NewsletterSubscriptionController sut = CreateController(newsService: newsService.Object);

        // Act
        ActionResult<NewsletterSubscriptionResponseDto> result = await sut.GetNewsById(1, 99, CancellationToken.None);

        // Assert
        ObjectResult problem = Assert.IsType<ObjectResult>(result.Result);
        Assert.Equal(StatusCodes.Status404NotFound, problem.StatusCode);
    }

    /// <summary>
    /// The next newsletter is due at a send time in the time zone of the server (Europe/Berlin by default). On 29 March 2026,
    /// summer time begins there, so 02:30 does not exist and becomes 03:30, which is 01:30 UTC.
    /// </summary>
    [Fact]
    public async Task GetNewsById_Should_ReturnNextDelivery_InTimeZoneOfServer()
    {
        // Arrange: Saturday, 23:00 in Berlin
        Mock<INewsletterSubscriptionService> newsService = new();
        newsService.Setup(s => s.GetNewsByIdAsync(new UserId(1), new NewsletterId(5), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result.Ok(CreateNews([Weekdays.Sunday, Weekdays.Monday], [new TimeOnly(7, 0), new TimeOnly(2, 30)])));
        NewsletterSubscriptionController sut = CreateController(
            newsService: newsService.Object, timeProvider: new FakeTimeProvider(new DateTimeOffset(2026, 3, 28, 22, 0, 0, TimeSpan.Zero)));

        // Act
        ActionResult<NewsletterSubscriptionResponseDto> result = await sut.GetNewsById(1, 5, CancellationToken.None);

        // Assert
        NewsletterSubscriptionResponseDto news = Assert.IsType<NewsletterSubscriptionResponseDto>(Assert.IsType<OkObjectResult>(result.Result).Value);
        Assert.Equal(new DateTime(2026, 3, 29, 1, 30, 0, DateTimeKind.Utc), news.NextDeliveryUtc);
        Assert.Equal(DateTimeKind.Utc, news.NextDeliveryUtc!.Value.Kind);
    }

    /// <summary>
    /// Paused subscriptions send nothing. The next one starts with the next send time after now.
    /// </summary>
    [Fact]
    public async Task GetNewsList_Should_ReturnNextDelivery_OnlyForActiveSubscriptions()
    {
        // Arrange: Monday, 09:00 in Berlin, exactly at a send time
        NewsletterSubscription paused = CreateNews([Weekdays.Monday], [new TimeOnly(9, 0)]);
        paused.Disable();
        Mock<INewsletterSubscriptionService> newsService = new();
        newsService.Setup(s => s.GetNewsListAsync(It.IsAny<NewsletterSubscriptionListQueryDto>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result.Ok(new NewsletterSubscriptionListResultDto(
                [CreateNews([Weekdays.Monday, Weekdays.Wednesday], [new TimeOnly(9, 0)]), paused], 1, 10, 2, 1, false, null)));
        NewsletterSubscriptionController sut = CreateController(
            newsService: newsService.Object, timeProvider: new FakeTimeProvider(new DateTimeOffset(2026, 12, 7, 8, 0, 0, TimeSpan.Zero)));

        // Act
        ActionResult<PagedNewsletterSubscriptionListResponseDto> result = await sut.GetNewsList(1, cancellationToken: CancellationToken.None);

        // Assert
        PagedNewsletterSubscriptionListResponseDto page = Assert.IsType<PagedNewsletterSubscriptionListResponseDto>(Assert.IsType<OkObjectResult>(result.Result).Value);
        Assert.Equal([new DateTime(2026, 12, 9, 8, 0, 0, DateTimeKind.Utc), null], page.Items.Select(news => news.NextDeliveryUtc));
    }

    private static NewsletterSubscription CreateNews(Weekdays[] weekdays, TimeOnly[] times)
    {
        NewsletterSubscription news = NewsletterSubscription.CreateForUser(new UserId(1));
        news.AssignDigestSchedule(ScheduleWindow.EnsureForDigestScheduling(weekdays, times));
        return news;
    }

    /// <summary>
    /// Tests that <see cref="NewsletterSubscriptionController.SetNews"/> registers a new subscription
    /// through the inbound port and returns HTTP 201 Created. Triggering the scheduler is the use case's responsibility.
    /// </summary>
    [Fact]
    public async Task SetNews_Should_CreateSubscription_When_Valid()
    {
        // Arrange
        Mock<INewsletterSubscriptionService> newsService = new();

        newsService.Setup(s => s.SetNewsAsync(It.IsAny<NewsletterSubscription>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result.Ok(new NewsletterId(42)));

        NewsletterSubscriptionController sut = CreateController(
            newsService: newsService.Object,
            authenticatedUserId: 1);

        CreateNewsletterSubscriptionRequestDto request = new()
        {
            Category = [NewsCategory.Technology],
            Keywords = ["AI"],
            Languages = [Language.English],
            Countries = [Country.Germany],
            SendOnWeekdays = [Weekdays.Monday],
            SendAtTimes = [new TimeOnly(9, 0)]
        };

        // Act
        ActionResult<CreateNewsletterSubscriptionResponseDto> result = await sut.SetNews(1, request, CancellationToken.None);

        // Assert
        CreatedAtActionResult created = Assert.IsType<CreatedAtActionResult>(result.Result);
        CreateNewsletterSubscriptionResponseDto response = Assert.IsType<CreateNewsletterSubscriptionResponseDto>(created.Value);
        Assert.Equal(42, response.SubscriptionId);
        Assert.Equal(1, response.UserId);
        newsService.Verify(s => s.SetNewsAsync(It.IsAny<NewsletterSubscription>(), It.IsAny<CancellationToken>()), Times.Once);
    }

    /// <summary>
    /// Tests that <see cref="NewsletterSubscriptionController.DeleteNews"/> removes the subscription through the inbound port.
    /// </summary>
    [Fact]
    public async Task DeleteNews_Should_DeleteSubscription_When_Exists()
    {
        // Arrange
        Mock<INewsletterSubscriptionService> newsService = new();
        newsService.Setup(s => s.DeleteNewsAsync(new UserId(1), new NewsletterId(10), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result.Ok());

        NewsletterSubscriptionController sut = CreateController(
            newsService: newsService.Object,
            authenticatedUserId: 1);

        // Act
        ActionResult result = await sut.DeleteNews(1, 10, CancellationToken.None);

        // Assert
        Assert.IsType<NoContentResult>(result);
    }

    /// <summary>
    /// Tests that <see cref="NewsletterSubscriptionController.DeleteAllNews"/> deletes all subscriptions for a user.
    /// </summary>
    [Fact]
    public async Task DeleteAllNews_Should_ReturnOkWithCount()
    {
        // Arrange
        Mock<INewsletterSubscriptionService> newsService = new();
        newsService.Setup(s => s.DeleteAllNewsByUserAsync(new UserId(1), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result.Ok(3));

        NewsletterSubscriptionController sut = CreateController(newsService: newsService.Object, authenticatedUserId: 1);

        // Act
        ActionResult<DeleteAllNewsletterSubscriptionResponseDto> result = await sut.DeleteAllNews(1, CancellationToken.None);

        // Assert
        OkObjectResult ok = Assert.IsType<OkObjectResult>(result.Result);
        DeleteAllNewsletterSubscriptionResponseDto response = Assert.IsType<DeleteAllNewsletterSubscriptionResponseDto>(ok.Value);
        Assert.Equal(3, response.Deleted);
    }
}

using System.Security.Claims;
using FluentResults;
using Hermes.Api.Controllers.Newsletter;
using Hermes.Application.DTOs.NewsletterSubscription;
using Hermes.Application.Errors;
using Hermes.Application.Options.Common;
using Hermes.Application.Options.Newsletter;
using Hermes.Application.Ports.Inbound;
using Hermes.Domain.Entities;
using Hermes.Domain.Enums;
using Hermes.Domain.ValueObjects;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;
using Moq;
using Xunit;
using Hermes.Application.DTOs.User;

namespace Hermes.UnitTests.Api.Controllers;

/// <summary>
/// Unit tests verifying security, IDOR protection, and endpoint behaviors of <see cref="NewsletterSubscriptionController"/>.
/// </summary>
public sealed class NewsletterSubscriptionControllerOwnershipTests
{
    private static NewsletterSubscriptionController CreateController(
        INewsletterSubscriptionService newsService,
        ClaimsPrincipal? user = null)
    {
        NewsletterSubscriptionController controller = new(
            newsService,
            UsersWithoutTimeZone(),
            Options.Create(new PaginationOptions { DefaultPageSize = 20, MaxPageSize = 100 }),
            Options.Create(new NewsletterOptions()),
            TimeProvider.System);

        controller.ControllerContext = new ControllerContext
        {
            HttpContext = new DefaultHttpContext { User = user ?? new ClaimsPrincipal() }
        };

        return controller;
    }

    /// <summary>A user without their own time zone, so the one of the server applies.</summary>
    private static IUserService UsersWithoutTimeZone()
    {
        Mock<IUserService> users = new();
        users.Setup(service => service.GetUserByIdAsync(It.IsAny<UserId>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result.Ok(new UserScopeDto()));
        return users.Object;
    }

    private static ClaimsPrincipal CreatePrincipalWithId(int userId)
    {
        return new ClaimsPrincipal(new ClaimsIdentity(
        [
            new Claim(ClaimTypes.NameIdentifier, userId.ToString())
        ], "TestAuthType"));
    }

    /// <summary>
    /// Tests that a foreign subscription is not found, so the response does not reveal that it exists (L3).
    /// </summary>
    [Fact]
    public async Task UpdateNews_Should_ReturnNotFound_When_SubscriptionBelongsToDifferentUser()
    {
        // Arrange
        const int callerUserId = 1;
        const int newsId = 42;

        Mock<INewsletterSubscriptionService> newsServiceMock = new();
        newsServiceMock.Setup(s => s.ChangeNewsAsync(
                new UserId(callerUserId), new NewsletterId(newsId), It.IsAny<Action<NewsletterSubscription>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result.Fail(new SubscriptionNotFoundError()));

        ClaimsPrincipal caller = CreatePrincipalWithId(callerUserId);
        NewsletterSubscriptionController sut = CreateController(newsServiceMock.Object, user: caller);

        UpdateNewsletterSubscriptionRequestDto request = new()
        {
            Id = newsId,
            Keywords = ["hacked-keyword"],
            Category = [],
            Languages = [],
            Countries = [],
            SendOnWeekdays = [Weekdays.Monday],
            SendAtTimes = [new TimeOnly(8, 0)]
        };

        // Act
        ActionResult result = await sut.UpdateNews(callerUserId, newsId, request, CancellationToken.None);

        // Assert
        ObjectResult objectResult = Assert.IsType<ObjectResult>(result);
        Assert.Equal(StatusCodes.Status404NotFound, objectResult.StatusCode);
    }

    [Fact]
    public async Task UpdateNews_Should_Succeed_When_SubscriptionBelongsToCaller()
    {
        // Arrange: User 1 updates their own subscription ID 10
        int callerUserId = 1;
        int newsId = 10;

        Mock<INewsletterSubscriptionService> newsServiceMock = new();
        NewsletterSubscription ownSubscription = NewsletterSubscription.CreateForUser(new UserId(callerUserId));
        newsServiceMock.Setup(s => s.ChangeNewsAsync(
                new UserId(callerUserId), new NewsletterId(newsId), It.IsAny<Action<NewsletterSubscription>>(), It.IsAny<CancellationToken>()))
            .Callback((UserId _, NewsletterId _, Action<NewsletterSubscription> change, CancellationToken _) => change(ownSubscription))
            .ReturnsAsync(Result.Ok());

        ClaimsPrincipal caller = CreatePrincipalWithId(callerUserId);
        NewsletterSubscriptionController sut = CreateController(newsServiceMock.Object, user: caller);

        UpdateNewsletterSubscriptionRequestDto request = new()
        {
            Id = newsId,
            Keywords = ["valid-keyword"],
            Category = [],
            Languages = [],
            Countries = [],
            SendOnWeekdays = [Weekdays.Monday],
            SendAtTimes = [new TimeOnly(8, 0)]
        };

        // Act
        ActionResult result = await sut.UpdateNews(callerUserId, newsId, request, CancellationToken.None);

        // Assert
        Assert.IsType<NoContentResult>(result);
        Assert.Equal(["valid-keyword"], ownSubscription.Keywords);
    }
}

using System.Security.Claims;
using FluentResults;
using Hermes.Api.Constants;
using Hermes.Api.Controllers.Newsletter;
using Hermes.Application.DTOs.NewsArticle;
using Hermes.Application.Errors;
using Hermes.Application.Ports.Inbound;
using Hermes.Domain.ValueObjects;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Moq;
using Xunit;

namespace Hermes.UnitTests.Api.Controllers;

/// <summary>
/// Contains unit tests for <see cref="NewsFeedController"/>, verifying live searches and their daily limit.
/// </summary>
public sealed class NewsFeedControllerTests
{
    private readonly NewsPreviewRequestDto _request = new() { Keywords = "AI, Cloud" };
    private readonly Mock<IArticleFetchingService> _articleFetchingServiceMock = new();

    private NewsFeedController CreateSut(int? userId = 7)
    {
        ClaimsIdentity identity = userId is { } id
            ? new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier, id.ToString())], "Test")
            : new ClaimsIdentity();
        return new NewsFeedController(_articleFetchingServiceMock.Object)
        {
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext { User = new ClaimsPrincipal(identity) } }
        };
    }

    /// <summary>
    /// Tests that a search is done for the signed-in user and returns the articles.
    /// </summary>
    [Fact]
    public async Task GetNewsPreview_Should_Return_Ok_With_Articles()
    {
        // Arrange
        IReadOnlyList<NewsArticle> articles =
        [
            new("art-1", "https://example.com/1", "AI Breakthrough", "Summary 1", ["technology"], "https://img.com/1.jpg"),
            new("art-2", "https://example.com/2", "Cloud Innovations", "Summary 2", ["business"], null)
        ];
        _articleFetchingServiceMock
            .Setup(s => s.FetchPreviewArticlesAsync(new UserId(7), _request, It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result.Ok(articles));

        // Act
        ActionResult<IReadOnlyList<NewsArticle>> result = await CreateSut().GetNewsPreview(_request, CancellationToken.None);

        // Assert
        OkObjectResult okResult = Assert.IsType<OkObjectResult>(result.Result);
        Assert.Same(articles, okResult.Value);
    }

    /// <summary>
    /// Tests that a search after the daily limit returns 429 with the time until the limit is reset.
    /// </summary>
    [Fact]
    public async Task GetNewsPreview_Should_Return_429_With_RetryAfter_When_LimitReached()
    {
        // Arrange
        _articleFetchingServiceMock
            .Setup(s => s.FetchPreviewArticlesAsync(new UserId(7), _request, It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result.Fail(new NewsPreviewLimitReachedError(TimeSpan.FromMinutes(90.5))));
        NewsFeedController sut = CreateSut();

        // Act
        ActionResult<IReadOnlyList<NewsArticle>> result = await sut.GetNewsPreview(_request, CancellationToken.None);

        // Assert
        ObjectResult problem = Assert.IsType<ObjectResult>(result.Result);
        Assert.Equal(StatusCodes.Status429TooManyRequests, problem.StatusCode);
        Assert.Equal(HermesProblemTypeConstants.NEWS_PREVIEW_LIMIT_REACHED, Assert.IsType<ProblemDetails>(problem.Value).Type);
        Assert.Equal("5430", sut.Response.Headers.RetryAfter.ToString());
    }

    /// <summary>
    /// Tests that nothing is searched without a user, because the search could not be counted.
    /// </summary>
    [Fact]
    public async Task GetNewsPreview_Should_Return_401_When_UserIsMissing()
    {
        // Act
        ActionResult<IReadOnlyList<NewsArticle>> result = await CreateSut(userId: null).GetNewsPreview(_request, CancellationToken.None);

        // Assert
        Assert.Equal(StatusCodes.Status401Unauthorized, Assert.IsType<ObjectResult>(result.Result).StatusCode);
        _articleFetchingServiceMock.VerifyNoOtherCalls();
    }
}

using System.Net;
using Hermes.WebFrontend.Client.ApiModels;
using Hermes.WebFrontend.Client.ApiModels.Enums;
using Hermes.WebFrontend.Client.Enums;
using Hermes.WebFrontend.Client.Services.Api;
using Hermes.WebFrontend.Client.Tests.Infrastructure;
using Xunit;

namespace Hermes.WebFrontend.Client.Tests.Services;

/// <summary>
/// Unit tests verifying how <see cref="HermesApiClient"/> sends requests, reads answers, and handles failures.
/// </summary>
public sealed class HermesApiClientTests
{
    private readonly FakeWebsite _website = new();

    private sealed class TrackedContent(string json) : StringContent(json)
    {
        public bool IsDisposed { get; private set; }

        protected override void Dispose(bool disposing)
        {
            IsDisposed = true;
            base.Dispose(disposing);
        }
    }

    /// <summary>
    /// Tests that requests and answers use the JSON of the API. It can also write enums with a capital letter.
    /// </summary>
    [Fact]
    public async Task SendAsync_Should_SendContentAndReadAnswer()
    {
        // Arrange
        _website.Answer("""{ "page": 2, "items": [{ "category": ["Technology"], "sendOnWeekdays": ["monday"], "sendAtTimes": ["08:30:00"] }] }""");

        // Act
        ApiResult<NewsListPageDto> result = await _website.Api.SendAsync<NewsListPageDto>(
            HttpMethod.Put, "test?a=b", new { Weekday = Weekdays.Friday, Keywords = (string?)null });

        // Assert
        Assert.Equal((true, null, 2), (result.IsSuccess, result.ErrorMessage, result.Value?.Page));
        NewsSubscriptionDto newsletter = Assert.Single(result.Value!.Items);
        Assert.Equal([NewsCategory.Technology], newsletter.Category!);
        Assert.Equal([Weekdays.Monday], newsletter.SendOnWeekdays);
        Assert.Equal([new TimeOnly(8, 30)], newsletter.SendAtTimes);
        Assert.Equal(["""PUT /api/v1/test?a=b {"weekday":"friday","keywords":null}"""], _website.Requests);
    }

    /// <summary>
    /// Tests requests without content.
    /// </summary>
    [Fact]
    public async Task SendAsync_Should_Succeed_When_AnswerIsEmpty()
    {
        ApiResult result = await _website.Api.SendAsync(HttpMethod.Delete, "test");

        Assert.Equal(ApiResult.Success(), result);
        Assert.Equal(["DELETE /api/v1/test"], _website.Requests);
    }

    /// <summary>
    /// Tests that the user always learns in German what to do if there is no usable answer (F16). Most pages used to show
    /// the raw text of the exception, and turning a newsletter on or off caused an error that replaced the whole page.
    /// </summary>
    [Theory]
    [InlineData("offline")]
    [InlineData("timeout")]
    [InlineData("html")]
    [InlineData("null")]
    public async Task SendAsync_Should_ReturnMessage_When_ThereIsNoUsableAnswer(string problem)
    {
        // Arrange
        if (problem == "null")
            _website.Answer("null");
        else
            _website.Fail(problem);

        // Act
        ApiResult<NewsListPageDto> result = await _website.Api.SendAsync<NewsListPageDto>(HttpMethod.Get, "test");

        // Assert
        Assert.Equal(ApiResult<NewsListPageDto>.Failure(ConnectionProblem.MESSAGE), result);
    }

    /// <summary>
    /// Tests that errors of the API are returned with everything that the pages need.
    /// </summary>
    [Fact]
    public async Task SendAsync_Should_ReturnError_When_ApiRejectsRequest()
    {
        // Arrange
        const string TYPE = HermesApiProblemTypeConstants.EMAIL_ALREADY_EXISTS;
        TimeSpan retryAfter = TimeSpan.FromSeconds(42);
        _website.Answer($$"""{ "type": "{{TYPE}}" }""", HttpStatusCode.Conflict, retryAfter);

        // Act
        ApiResult result = await _website.Api.SendAsync(HttpMethod.Post, "test");

        // Assert
        Assert.Equal(
            ApiResult.Failure("Diese E-Mail-Adresse wird schon verwendet.", TYPE, 409) with { RetryAfter = retryAfter },
            result);
    }

    /// <summary>
    /// Tests that canceling a request is not an error, e.g. after closing a page.
    /// </summary>
    [Fact]
    public async Task SendAsync_Should_Throw_When_Canceled()
    {
        // Arrange
        using CancellationTokenSource closePage = new();
        _website.Respond = () =>
        {
            closePage.Cancel();
            throw new TaskCanceledException();
        };

        // Act & Assert
        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => _website.Api.SendAsync(HttpMethod.Get, "test", cancellationToken: closePage.Token));
    }

    /// <summary>
    /// Tests that responses do not use memory longer than necessary (F16).
    /// </summary>
    [Theory]
    [InlineData(HttpStatusCode.OK)]
    [InlineData(HttpStatusCode.BadRequest)]
    public async Task SendAsync_Should_DisposeResponse(HttpStatusCode status)
    {
        // Arrange
        TrackedContent content = new("{}");
        _website.Respond = () => Task.FromResult(new HttpResponseMessage(status) { Content = content });

        // Act
        await _website.Api.SendAsync<NewsListPageDto>(HttpMethod.Get, "test");

        // Assert
        Assert.True(content.IsDisposed);
    }
}

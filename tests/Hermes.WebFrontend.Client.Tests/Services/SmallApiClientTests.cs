using System.Net;
using Hermes.WebFrontend.Client.ApiModels;
using Hermes.WebFrontend.Client.ApiModels.Enums;
using Hermes.WebFrontend.Client.Services.Api;
using Hermes.WebFrontend.Client.Tests.Infrastructure;
using Xunit;

namespace Hermes.WebFrontend.Client.Tests.Services;

/// <summary>
/// Tests the clients that only send one request to the API. The other ones have their own tests.
/// </summary>
public sealed class SmallApiClientTests
{
    private readonly FakeWebsite _website = new();

    [Fact]
    public async Task RegisterAsync_Should_CreateAccount()
    {
        // Arrange
        _website.Answer("""{"userId":42,"name":"Erika"}""", HttpStatusCode.Created);

        // Act
        ApiResult<UserScopeDto> result = await new AuthApiClient(_website.Api).RegisterAsync(
            new RegisterRequestDto { Name = "Erika", Email = "erika@example.org", Password = "secret" });

        // Assert
        Assert.Equal(42, result.Value!.UserId);
        Assert.Equal(
            ["""POST /api/v1/users {"name":"Erika","email":"erika@example.org","password":"secret"}"""], _website.Requests);
    }

    [Fact]
    public async Task GetPreviewArticlesAsync_Should_SendFilters()
    {
        // Arrange
        _website.Answer("""[{"title":"Klimagipfel"}]""");

        // Act
        ApiResult<IReadOnlyList<NewsArticleDto>> result = await new NewsFeedApiClient(_website.Api).GetPreviewArticlesAsync(
            new NewsPreviewRequestDto { Keywords = "Klima", Categories = [NewsCategory.Business], Languages = [Language.German] });

        // Assert
        Assert.Equal("Klimagipfel", Assert.Single(result.Value!).Title);
        Assert.Equal(
            ["""POST /api/v1/news/preview {"keywords":"Klima","categories":["business"],"languages":["german"],"countries":null}"""],
            _website.Requests);
    }
}

using Hermes.WebFrontend.Client.ApiModels.Enums;
using Hermes.WebFrontend.Client.Services.Api;
using Hermes.WebFrontend.Client.Tests.Infrastructure;
using Xunit;

namespace Hermes.WebFrontend.Client.Tests.Services;

/// <summary>
/// Unit tests verifying how <see cref="NewsSubscriptionApiClient"/> asks for newsletters. The tests of the view models
/// verify its other requests.
/// </summary>
public sealed class NewsSubscriptionApiClientTests
{
    /// <summary>
    /// Tests that only the selected filters are sent, and that the search can contain any characters.
    /// </summary>
    [Theory]
    [InlineData(false, null, null, "?page=2&pageSize=10&sort=id")]
    [InlineData(false, " ", null, "?page=2&pageSize=10&sort=id")]
    [InlineData(true, " Klima & Wärme ", NewsCategory.Business, "?page=2&pageSize=10&sort=-id&q=Klima%20%26%20W%C3%A4rme&category=1")]
    public async Task GetPageAsync_Should_SendFilters(bool sortDescending, string? search, NewsCategory? category, string expectedQuery)
    {
        // Arrange
        FakeWebsite website = new();
        NewsSubscriptionApiClient sut = new(website.Api);

        // Act
        await sut.GetPageAsync(42, page: 2, pageSize: 10, sortDescending, search, category);

        // Assert
        Assert.Equal([$"GET /api/v1/users/42/newsletter-subscriptions{expectedQuery}"], website.Requests);
    }
}

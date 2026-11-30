using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using Hermes.Domain.Enums;
using Hermes.IntegrationTests.Auth;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Extensions.DependencyInjection;

namespace Hermes.IntegrationTests.Infrastructure;

/// <summary>
/// Tests the limit for the size of requests (H10) with a real web server. The server of the other tests has no such limit.
/// </summary>
[Trait("Integration", "Docker")]
[Collection(nameof(HermesIntegrationCollection))]
public sealed class LargeRequestIntegrationTests : IDisposable
{
    private readonly HermesApiWebApplicationFactory _api;
    private readonly HttpClient _client;

    public LargeRequestIntegrationTests(MySqlApiFixture fixture)
    {
        _api = new HermesApiWebApplicationFactory(fixture.ConnectionString);
        _api.UseKestrel(0);
        _api.StartServer();
        string address = _api.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.Single();
        _client = new HttpClient { BaseAddress = new Uri(address) };
    }

    public void Dispose()
    {
        _client.Dispose();
        _api.Dispose();
    }

    /// <summary>
    /// Tests that large requests are rejected before their content is processed, even if their size is not known at first.
    /// Nobody has to be signed in for this.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Too_large_request_returns_RequestEntityTooLarge(bool isChunked)
    {
        using HttpRequestMessage request = new(HttpMethod.Post, "/api/v1/auth/login")
        {
            Content = CreateJson(new { email = "erika@example.test", password = new string('a', 64 * 1024) })
        };
        request.Headers.TransferEncodingChunked = isChunked;

        using HttpResponseMessage response = await _client.SendAsync(request);

        Assert.Equal(
            (HttpStatusCode.RequestEntityTooLarge, "application/problem+json"),
            (response.StatusCode, response.Content.Headers.ContentType?.MediaType));
    }

    /// <summary>
    /// Tests that the largest possible newsletter can be saved. Like in the app, each umlaut needs six bytes ("\u00fc").
    /// </summary>
    [Fact]
    public async Task Largest_newsletter_can_be_saved()
    {
        // Arrange
        (int userId, string email) = await AuthIntegrationFlows.RegisterUserAsync(_client);
        string token = await AuthIntegrationFlows.LoginAndGetAccessAsync(_client, email, AuthIntegrationFlows.DEFAULT_PASSWORD);
        using HttpRequestMessage request = new(HttpMethod.Post, $"/api/v1/users/{userId}/newsletter-subscriptions")
        {
            Content = CreateJson(new
            {
                keywords = Enumerable.Range(10, 20).Select(number => new string('ü', 98) + number),
                category = Enum.GetNames<NewsCategory>(),
                languages = Enum.GetNames<Language>(),
                countries = Enum.GetNames<Country>(),
                sendOnWeekdays = Enum.GetNames<Weekdays>(),
                sendAtTimes = Enumerable.Range(0, 24).Select(hour => new TimeOnly(hour, 0)),
                isEnabled = false
            })
        };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);

        // Act
        using HttpResponseMessage response = await _client.SendAsync(request);

        // Assert
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
    }

    private static StringContent CreateJson(object content) => new(JsonSerializer.Serialize(content), Encoding.UTF8, "application/json");
}

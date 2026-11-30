using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Hermes.WebFrontend.Middleware;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Options;
using Xunit;

namespace Hermes.WebFrontend.Client.Tests.WebHost;

/// <summary>
/// Tests that the browser reaches the API through the website (F6), with a small real API that shows what arrives there.
/// </summary>
public sealed class ApiProxyTests(WebApplicationFactory<SecurityHeadersMiddleware> factory)
    : IClassFixture<WebApplicationFactory<SecurityHeadersMiddleware>>, IAsyncLifetime
{
    private FakeApi _api = null!;

    public async Task InitializeAsync() => _api = await FakeApi.StartAsync();

    public async Task DisposeAsync() => await _api.DisposeAsync();

    /// <summary>
    /// Tests that requests arrive unchanged. The API must see the address of the visitor, because it limits requests per
    /// address. Visitors must not be able to send another one.
    /// </summary>
    [Fact]
    public async Task Requests_arrive_unchanged_and_with_the_address_of_the_visitor()
    {
        // Arrange
        using WebApplicationFactory<SecurityHeadersMiddleware> website = factory.CreateWebsite(_api.Address);
        using HttpClient browser = website.CreateBrowser();
        using HttpRequestMessage request = new(HttpMethod.Post, "/api/v1/users?page=2&q=a%20b")
        {
            Content = JsonContent.Create(new { name = "Änne" }),
        };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", "token");
        request.Headers.Add("X-Forwarded-For", "198.51.100.1");
        request.Headers.Add("X-Forwarded-Proto", "ftp");

        // Act
        using HttpResponseMessage response = await browser.SendAsync(request);

        // Assert
        FakeApi.ApiRequest arrived = Assert.Single(_api.Requests);
        Assert.Equal(("POST", "users", "?page=2&q=a%20b"), (arrived.Method, arrived.Path, arrived.Query));
        Assert.Equal("Änne", JsonDocument.Parse(arrived.Body).RootElement.GetProperty("name").GetString());
        Assert.Equal("Bearer token", arrived.GetHeader("Authorization"));
        Assert.Equal(TestWebsite.Visitor.ToString(), arrived.GetHeader("X-Forwarded-For"));
        Assert.Equal("https", arrived.GetHeader("X-Forwarded-Proto"));
    }

    /// <summary>
    /// Tests that empty error responses of the API stay empty. Otherwise, the app would get the page for unknown addresses.
    /// </summary>
    [Theory]
    [InlineData(HttpStatusCode.Unauthorized)]
    [InlineData(HttpStatusCode.NotFound)]
    [InlineData(HttpStatusCode.InternalServerError)]
    public async Task Empty_error_responses_stay_unchanged(HttpStatusCode status)
    {
        _api.RespondWith("users", Results.StatusCode((int)status));
        using WebApplicationFactory<SecurityHeadersMiddleware> website = factory.CreateWebsite(_api.Address);
        using HttpClient browser = website.CreateBrowser();

        using HttpResponseMessage response = await browser.GetAsync("/api/v1/users");

        Assert.Equal((status, ""), (response.StatusCode, await response.Content.ReadAsStringAsync()));
    }

    /// <summary>
    /// Tests that the response is also empty if the API is not running, so the app can show its own message.
    /// </summary>
    [Fact]
    public async Task Unreachable_api_returns_502()
    {
        using WebApplicationFactory<SecurityHeadersMiddleware> website = factory.CreateWebsite("http://127.0.0.1:9");
        using HttpClient browser = website.CreateBrowser();

        using HttpResponseMessage response = await browser.GetAsync("/api/v1/users");

        Assert.Equal((HttpStatusCode.BadGateway, ""), (response.StatusCode, await response.Content.ReadAsStringAsync()));
    }

    /// <summary>
    /// Tests that the API keeps its own, stricter Content-Security-Policy, e.g. for the page to unsubscribe.
    /// </summary>
    [Fact]
    public async Task Security_headers_of_the_api_are_kept()
    {
        _api.Responses["unsubscribe"] = context =>
        {
            context.Response.Headers.ContentSecurityPolicy = "default-src 'none'";
            return Task.FromResult(Results.Ok());
        };
        using WebApplicationFactory<SecurityHeadersMiddleware> website = factory.CreateWebsite(_api.Address);
        using HttpClient browser = website.CreateBrowser();

        using HttpResponseMessage response = await browser.GetAsync("/api/v1/unsubscribe");

        Assert.Equal("default-src 'none'", Assert.Single(response.Headers.GetValues("Content-Security-Policy")));
    }

    /// <summary>
    /// Tests that the website does not start with an address that cannot work. Without this check, every request would fail.
    /// </summary>
    [Theory]
    [InlineData("")]
    [InlineData("hermes-api:5165")]
    [InlineData("ftp://hermes-api")]
    [InlineData("/api")]
    public void Website_does_not_start_with_an_invalid_api_address(string address)
    {
        using WebApplicationFactory<SecurityHeadersMiddleware> website = factory.CreateWebsite(address);

        OptionsValidationException exception = Assert.Throws<OptionsValidationException>(() => website.CreateClient());

        Assert.Contains("ApiBaseUrl", exception.Message);
    }

    /// <summary>
    /// Tests that the app may only connect to the website. Hot reload also needs a WebSocket, but only in development.
    /// </summary>
    [Theory]
    [InlineData("Production", "connect-src 'self';")]
    [InlineData("Development", "connect-src 'self' ws://localhost:* wss://localhost:*;")]
    public async Task App_may_only_connect_to_the_website(string environment, string expected)
    {
        using WebApplicationFactory<SecurityHeadersMiddleware> website = factory.CreateWebsite(_api.Address, ("environment", environment));
        using HttpClient browser = website.CreateBrowser();

        using HttpResponseMessage response = await browser.GetAsync("/login");

        Assert.Contains(expected, Assert.Single(response.Headers.GetValues("Content-Security-Policy")));
    }

    /// <summary>
    /// Tests that the website trusts the headers of a configured proxy that handles HTTPS, but not of anyone else. Otherwise,
    /// browsers would never be told to always use HTTPS (L13), or visitors could send another address.
    /// </summary>
    [Theory]
    [InlineData("203.0.113.0/24", "https", "198.51.100.1", true)]
    [InlineData("192.0.2.0/24", "http", "203.0.113.5", false)]
    public async Task Only_configured_proxies_are_trusted(string trustedNetwork, string expectedScheme, string expectedAddress, bool expectsHsts)
    {
        // Arrange
        using WebApplicationFactory<SecurityHeadersMiddleware> website = factory.CreateWebsite(
            _api.Address, ("environment", "Production"), ("ForwardedHeaders:KnownNetworks:0", trustedNetwork));
        using HttpClient browser = website.CreateBrowser("http://hermes.example");
        using HttpRequestMessage request = new(HttpMethod.Get, "/api/v1/users");
        request.Headers.Add("X-Forwarded-For", "198.51.100.1");
        request.Headers.Add("X-Forwarded-Proto", "https");

        // Act
        using HttpResponseMessage response = await browser.SendAsync(request);

        // Assert
        FakeApi.ApiRequest arrived = Assert.Single(_api.Requests);
        Assert.Equal((expectedAddress, expectedScheme), (arrived.GetHeader("X-Forwarded-For"), arrived.GetHeader("X-Forwarded-Proto")));
        Assert.Equal(expectsHsts, response.Headers.Contains("Strict-Transport-Security"));
    }
}

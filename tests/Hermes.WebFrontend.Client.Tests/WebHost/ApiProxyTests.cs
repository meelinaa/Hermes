using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Hermes.WebFrontend.Client.Services.Auth;
using Hermes.WebFrontend.Middleware;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Xunit;

namespace Hermes.WebFrontend.Client.Tests.WebHost;

/// <summary>
/// Tests that the browser reaches the API through the website (F6), with a small real API that shows what arrives there.
/// </summary>
public sealed class ApiProxyTests(WebApplicationFactory<SecurityHeadersMiddleware> factory)
    : IClassFixture<WebApplicationFactory<SecurityHeadersMiddleware>>, IAsyncLifetime
{
    private static readonly IPAddress _visitor = IPAddress.Parse("203.0.113.5");

    private WebApplication _api = null!;

    public async Task InitializeAsync()
    {
        WebApplicationBuilder builder = WebApplication.CreateBuilder();
        builder.Logging.ClearProviders();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        _api = builder.Build();

        _api.Map("/api/v1/echo", async (HttpRequest request) =>
        {
            using StreamReader reader = new(request.Body);
            return Results.Json(new
            {
                request.Method,
                Url = request.Path + request.QueryString,
                Body = await reader.ReadToEndAsync(),
                Headers = request.Headers.ToDictionary(header => header.Key, header => header.Value.ToString()),
            });
        });
        _api.Map("/api/v1/empty/{status:int}", (int status) => Results.StatusCode(status));
        _api.Map("/api/v1/own-policy", (HttpResponse response) =>
        {
            response.Headers.ContentSecurityPolicy = "default-src 'none'";
            return "API";
        });
        await _api.StartAsync();
    }

    public async Task DisposeAsync() => await _api.DisposeAsync();

    /// <summary>
    /// Tests that requests arrive unchanged. The API must see the address of the visitor, because it limits requests per
    /// address. Visitors must not be able to send another one.
    /// </summary>
    [Fact]
    public async Task Requests_arrive_unchanged_and_with_the_address_of_the_visitor()
    {
        // Arrange
        using WebApplicationFactory<SecurityHeadersMiddleware> website = CreateWebsite(_api.Urls.Single());
        using HttpClient browser = CreateBrowser(website);
        using HttpRequestMessage request = new(HttpMethod.Post, "/api/v1/echo?page=2&q=a%20b")
        {
            Content = JsonContent.Create(new { name = "Änne" }),
        };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", "token");
        request.Headers.Add("X-Forwarded-For", "198.51.100.1");
        request.Headers.Add("X-Forwarded-Proto", "ftp");

        // Act
        using HttpResponseMessage response = await browser.SendAsync(request);
        JsonElement arrived = await response.Content.ReadFromJsonAsync<JsonElement>();

        // Assert
        Assert.Equal("POST", arrived.GetProperty("method").GetString());
        Assert.Equal("/api/v1/echo?page=2&q=a%20b", arrived.GetProperty("url").GetString());
        Assert.Equal("Änne", JsonDocument.Parse(arrived.GetProperty("body").GetString()!).RootElement.GetProperty("name").GetString());
        JsonElement headers = arrived.GetProperty("headers");
        Assert.Equal("Bearer token", headers.GetProperty("Authorization").GetString());
        Assert.Equal(_visitor.ToString(), headers.GetProperty("X-Forwarded-For").GetString());
        Assert.Equal("https", headers.GetProperty("X-Forwarded-Proto").GetString());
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
        using WebApplicationFactory<SecurityHeadersMiddleware> website = CreateWebsite(_api.Urls.Single());
        using HttpClient browser = CreateBrowser(website);

        using HttpResponseMessage response = await browser.GetAsync($"/api/v1/empty/{(int)status}");

        Assert.Equal((status, ""), (response.StatusCode, await response.Content.ReadAsStringAsync()));
    }

    /// <summary>
    /// Tests that the response is also empty if the API is not running, so the app can show its own message.
    /// </summary>
    [Fact]
    public async Task Unreachable_api_returns_502()
    {
        await _api.StopAsync();
        using WebApplicationFactory<SecurityHeadersMiddleware> website = CreateWebsite(_api.Urls.FirstOrDefault() ?? "http://127.0.0.1:9");
        using HttpClient browser = CreateBrowser(website);

        using HttpResponseMessage response = await browser.GetAsync("/api/v1/echo");

        Assert.Equal((HttpStatusCode.BadGateway, ""), (response.StatusCode, await response.Content.ReadAsStringAsync()));
    }

    /// <summary>
    /// Tests that the API keeps its own, stricter Content-Security-Policy, e.g. for the page to unsubscribe.
    /// </summary>
    [Fact]
    public async Task Security_headers_of_the_api_are_kept()
    {
        using WebApplicationFactory<SecurityHeadersMiddleware> website = CreateWebsite(_api.Urls.Single());
        using HttpClient browser = CreateBrowser(website);

        using HttpResponseMessage response = await browser.GetAsync("/api/v1/own-policy");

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
        using WebApplicationFactory<SecurityHeadersMiddleware> website = CreateWebsite(address);

        OptionsValidationException exception = Assert.Throws<OptionsValidationException>(() => website.CreateClient());

        Assert.Contains("ApiBaseUrl", exception.Message);
    }

    /// <summary>
    /// Tests that the app uses the address of the website for all requests, so it does not need to know where the API is.
    /// This also works with a fresh clone, on other domains, and in Docker.
    /// </summary>
    [Fact]
    public void App_sends_all_requests_to_the_website()
    {
        ServiceCollection services = new();
        services.AddLogging();
        services.AddSingleton<IConfiguration>(new ConfigurationBuilder().AddInMemoryCollection([new("ApiBaseUrl", "http://hermes-api:5165/")]).Build());
        services.AddSingleton<Microsoft.JSInterop.IJSRuntime>(Moq.Mock.Of<Microsoft.JSInterop.IJSRuntime>());
        services.AddSingleton<Microsoft.AspNetCore.Components.NavigationManager>(new Infrastructure.TestNavigationManager());
        services.AddHermesClientServices(new Uri("https://hermes.example/"));
        using ServiceProvider provider = services.BuildServiceProvider();
        using IServiceScope scope = provider.CreateScope();

        HttpClient api = scope.ServiceProvider.GetRequiredService<HttpClient>();
        HttpClient anonymous = provider.GetRequiredService<IHttpClientFactory>().CreateClient(AuthSessionService.ANONYMOUS_HTTP_CLIENT_NAME);

        Assert.Equal((new Uri("https://hermes.example/"), new Uri("https://hermes.example/")), (api.BaseAddress, anonymous.BaseAddress));
    }

    /// <summary>
    /// Tests that the app may only connect to the website. Hot reload also needs a WebSocket, but only in development.
    /// </summary>
    [Theory]
    [InlineData("Production", "connect-src 'self';")]
    [InlineData("Development", "connect-src 'self' ws://localhost:* wss://localhost:*;")]
    public async Task App_may_only_connect_to_the_website(string environment, string expected)
    {
        using WebApplicationFactory<SecurityHeadersMiddleware> website = CreateWebsite("http://127.0.0.1:9", environment: environment);
        using HttpClient browser = CreateBrowser(website);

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
        using WebApplicationFactory<SecurityHeadersMiddleware> website = CreateWebsite(_api.Urls.Single(), trustedNetwork, "Production");
        using HttpClient browser = CreateBrowser(website, "http://hermes.example");
        using HttpRequestMessage request = new(HttpMethod.Get, "/api/v1/echo");
        request.Headers.Add("X-Forwarded-For", "198.51.100.1");
        request.Headers.Add("X-Forwarded-Proto", "https");

        // Act
        using HttpResponseMessage response = await browser.SendAsync(request);
        JsonElement headers = (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("headers");

        // Assert
        Assert.Equal(expectedAddress, headers.GetProperty("X-Forwarded-For").GetString());
        Assert.Equal(expectedScheme, headers.GetProperty("X-Forwarded-Proto").GetString());
        Assert.Equal(expectsHsts, response.Headers.Contains("Strict-Transport-Security"));
    }

    private WebApplicationFactory<SecurityHeadersMiddleware> CreateWebsite(
        string apiAddress, string? trustedNetwork = null, string environment = "Development") =>
        factory.WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment(environment);
            builder.UseSetting("ApiBaseUrl", apiAddress);
            if (trustedNetwork is not null)
                builder.UseSetting("ForwardedHeaders:KnownNetworks:0", trustedNetwork);
            builder.ConfigureServices(services => services.AddSingleton<IStartupFilter>(new VisitorAddressFilter()));
        });

    private static HttpClient CreateBrowser(WebApplicationFactory<SecurityHeadersMiddleware> website, string address = "https://localhost") =>
        website.CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new Uri(address), AllowAutoRedirect = false });

    /// <summary>The test server has no network connection, so this adds the address of the visitor.</summary>
    private sealed class VisitorAddressFilter : IStartupFilter
    {
        public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app =>
        {
            app.Use((context, continuation) =>
            {
                context.Connection.RemoteIpAddress = _visitor;
                return continuation(context);
            });
            next(app);
        };
    }
}

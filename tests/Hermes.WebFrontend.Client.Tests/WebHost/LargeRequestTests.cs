using System.Net;
using System.Text;
using Hermes.WebFrontend.Client.Services.Auth;
using Hermes.WebFrontend.Middleware;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Hermes.WebFrontend.Client.Tests.WebHost;

/// <summary>
/// Tests the limit for the size of requests (H10) with a real web server. The server of the other tests has no such limit.
/// </summary>
public sealed class LargeRequestTests
{
    /// <summary>
    /// Tests that the website rejects large requests itself. They never reach the API completely.
    /// </summary>
    [Theory]
    [InlineData("/session")]
    [InlineData("/api/v1/auth/login")]
    public async Task Too_large_requests_are_rejected(string path)
    {
        // Arrange
        await using FakeApi api = await FakeApi.StartAsync();
        using WebApplicationFactory<SecurityHeadersMiddleware> factory = new();
        using WebApplicationFactory<SecurityHeadersMiddleware> website = factory.CreateWebsite(api.Address);
        website.UseKestrel(0);
        website.StartServer();
        string address = website.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.Single();
        using HttpClient browser = new() { BaseAddress = new Uri(address) };
        string password = new('a', 64 * 1024);
        using HttpRequestMessage request = new(HttpMethod.Post, path)
        {
            Content = new StringContent($$"""{"email":"erika@example.test","password":"{{password}}"}""", Encoding.UTF8, "application/json")
        };
        request.Headers.Add(AppHeader.NAME, AppHeader.VALUE);

        // Act
        using HttpResponseMessage response = await browser.SendAsync(request);

        // Assert
        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, response.StatusCode);
        Assert.Empty(api.Requests);
    }
}

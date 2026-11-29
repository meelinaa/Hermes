using System.Net;
using System.Net.Http.Json;
using Hermes.IntegrationTests.Infrastructure;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Xunit;

namespace Hermes.IntegrationTests.RateLimiting;

/// <summary>
/// Verifies the auth rate-limiting policies with rate limiting enabled (the shared factory disables it).
/// </summary>
[Trait("Integration", "Docker")]
[Collection(nameof(HermesIntegrationCollection))]
public sealed class AuthRateLimitingIntegrationTests(MySqlApiFixture fixture)
{
    /// <summary>
    /// Tests that rotating the client-controlled <c>X-Client-Key</c> header does not yield a fresh bucket per request (H4).
    /// Previously the header was part of the partition key, so the login limit (8/min) could be bypassed completely.
    /// </summary>
    [Fact]
    public async Task Login_Should_Return429_When_ClientRotatesXClientKeyHeader()
    {
        // Arrange
        using WebApplicationFactory<Hermes.Api.ApiWebApplicationMarker> rateLimitedFactory =
            fixture.Factory.WithWebHostBuilder(builder => builder.UseSetting("RateLimiting:Enabled", "true"));
        using HttpClient client = rateLimitedFactory.CreateClient();

        // Act
        List<HttpStatusCode> statusCodes = [];
        for (int attempt = 0; attempt < 12; attempt++)
        {
            using HttpRequestMessage request = new(HttpMethod.Post, "/api/v1/auth/login");
            request.Headers.Add("X-Client-Key", Guid.NewGuid().ToString("N"));
            request.Content = JsonContent.Create(new { nameOrEmail = "nobody@integration.hermes", password = "WrongPassword1!" });
            using HttpResponseMessage response = await client.SendAsync(request);
            statusCodes.Add(response.StatusCode);
        }

        // Assert: the first 8 are evaluated (401), the rest is throttled regardless of the header
        Assert.Contains(HttpStatusCode.TooManyRequests, statusCodes);
        Assert.Equal(8, statusCodes.Count(code => code != HttpStatusCode.TooManyRequests));
    }
}

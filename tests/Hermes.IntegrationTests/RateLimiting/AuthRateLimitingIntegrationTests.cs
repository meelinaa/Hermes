using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Hermes.IntegrationTests.Infrastructure;
using Microsoft.AspNetCore.Mvc.Testing;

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
            request.Content = JsonContent.Create(new { email = "nobody@integration.hermes", password = "WrongPassword1!" });
            using HttpResponseMessage response = await client.SendAsync(request);
            statusCodes.Add(response.StatusCode);
        }

        // Assert: the first 8 are evaluated (401), the rest is throttled regardless of the header
        Assert.Contains(HttpStatusCode.TooManyRequests, statusCodes);
        Assert.Equal(8, statusCodes.Count(code => code != HttpStatusCode.TooManyRequests));
    }

    /// <summary>
    /// Tests the limit of each policy per minute. The response after that says how long to wait.
    /// </summary>
    [Theory]
    [InlineData("POST", "/api/v1/users", 10)]
    [InlineData("POST", "/api/v1/auth/refresh", 30)]
    [InlineData("POST", "/api/v1/auth/password-reset-mails", 5)]
    [InlineData("POST", "/api/v1/auth/password-resets", 10)]
    [InlineData("PUT", "/api/v1/users/1", 8)]
    [InlineData("POST", "/api/v1/users/1/deletions", 8)]
    [InlineData("POST", "/api/v1/users/1/email-verifications", 8)]
    [InlineData("POST", "/api/v1/users/1/email-verifications/confirmations", 10)]
    [InlineData("POST", "/api/v1/news/preview", 30)]
    [InlineData("GET", "/api/v1/users/1/newsletter-subscriptions/1/preview", 30)]
    [InlineData("DELETE", "/api/v1/users/1/newsletter-subscriptions", 120)]
    public async Task Endpoint_Should_Return429WithRetryAfter_When_LimitIsReached(string method, string path, int limit)
    {
        // Arrange
        using WebApplicationFactory<Hermes.Api.ApiWebApplicationMarker> rateLimitedFactory =
            fixture.Factory.WithWebHostBuilder(builder => builder.UseSetting("RateLimiting:Enabled", "true"));
        using HttpClient client = rateLimitedFactory.CreateClient();

        // Act
        int accepted = 0;
        HttpResponseMessage response = await SendAsync();
        while (response.StatusCode != HttpStatusCode.TooManyRequests && accepted <= limit)
        {
            accepted++;
            response.Dispose();
            response = await SendAsync();
        }

        // Assert
        using (response)
        {
            Assert.Equal(limit, accepted);
            Assert.InRange(response.Headers.RetryAfter!.Delta!.Value.TotalSeconds, 1, 60);
            JsonElement problem = await response.Content.ReadFromJsonAsync<JsonElement>();
            Assert.Equal((429, "Too many requests."), (problem.GetProperty("status").GetInt32(), problem.GetProperty("title").GetString()));
        }

        async Task<HttpResponseMessage> SendAsync()
        {
            using HttpRequestMessage request = new(new HttpMethod(method), path) { Content = JsonContent.Create(new { }) };
            return await client.SendAsync(request);
        }
    }
}

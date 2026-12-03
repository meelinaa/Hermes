using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.RegularExpressions;
using Hermes.IntegrationTests.Infrastructure;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;

namespace Hermes.IntegrationTests.Auth;

/// <summary>
/// Checks all endpoints of the real API. Because the endpoints are read from the API itself, a new one without protection is
/// noticed as well.
/// </summary>
[Trait("Integration", "Docker")]
[Collection(nameof(HermesIntegrationCollection))]
public sealed class EndpointSecurityIntegrationTests(MySqlApiFixture fixture)
{
    /// <summary>
    /// Tests that exactly the expected endpoints can be used without signing in.
    /// </summary>
    [Fact]
    public void OnlyExpectedEndpoints_Should_BePublic() =>
        Assert.Equal(
            [
                "* /health/live",
                "* /health/ready",
                "GET /api/v1/newsletter-subscriptions/unsubscribe",
                "POST /api/v1/auth/login",
                "POST /api/v1/auth/password-reset-mails",
                "POST /api/v1/auth/password-resets",
                "POST /api/v1/auth/refresh",
                "POST /api/v1/newsletter-subscriptions/unsubscribe",
                "POST /api/v1/users",
            ],
            GetEndpoints().Where(endpoint => endpoint.IsPublic).Select(endpoint => $"{endpoint.Method} {endpoint.Path}").Order(StringComparer.Ordinal));

    /// <summary>
    /// Tests that every endpoint that changes data has a rate limit, with two exceptions: signing out must always work, and
    /// unsubscribing needs a valid signed link.
    /// </summary>
    [Fact]
    public void AllWriteEndpoints_Should_HaveRateLimit() =>
        Assert.Equal(
            ["POST /api/v1/auth/logout", "POST /api/v1/newsletter-subscriptions/unsubscribe"],
            GetEndpoints()
                .Where(endpoint => endpoint.Method is not ("GET" or "*") && !endpoint.HasRateLimit)
                .Select(endpoint => $"{endpoint.Method} {endpoint.Path}")
                .Order(StringComparer.Ordinal));

    /// <summary>
    /// Tests that users cannot change the log of their deliveries (L4), because only the worker knows what was sent. They used
    /// to be able to add any entries, e.g. for newsletters that were never sent.
    /// </summary>
    [Fact]
    public void DeliveryLog_Should_BeReadOnly() =>
        Assert.DoesNotContain(
            GetEndpoints(),
            endpoint => endpoint.Method != "GET" && endpoint.Path.Contains("notification", StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// Tests that all other endpoints reject requests without a token (401). Endpoints with a user in their path also reject
    /// tokens of other users (403).
    /// </summary>
    [Fact]
    public async Task ProtectedEndpoints_Should_RejectMissingAndForeignTokens()
    {
        // Arrange
        using HttpClient client = fixture.Factory.CreateClient();
        (int ownerId, _) = await AuthIntegrationFlows.RegisterUserAsync(client);
        (_, string otherEmail) = await AuthIntegrationFlows.RegisterUserAsync(client);
        string otherToken = await AuthIntegrationFlows.LoginAndGetAccessAsync(client, otherEmail, AuthIntegrationFlows.DEFAULT_PASSWORD);

        // Act
        List<string> results = [];
        int withUser = 0;
        foreach ((string method, string path, _, _) in GetEndpoints().Where(endpoint => !endpoint.IsPublic))
        {
            string url = Regex.Replace(path, @"\{(id|userId)(:\w+)?\}", ownerId.ToString()).Replace("{newsId:int}", "1");
            Assert.DoesNotContain("{", url);
            results.Add($"{method} {path} without a token: {await SendAsync(client, method, url, token: null)}");
            if (url != path)
            {
                withUser++;
                results.Add($"{method} {path} for another user: {await SendAsync(client, method, url, otherToken)}");
            }
        }

        // Assert
        Assert.True(withUser >= 11, $"Only {withUser} endpoints with a user were found.");
        Assert.DoesNotContain(results, result => !result.EndsWith("without a token: Unauthorized") && !result.EndsWith("for another user: Forbidden"));
    }

    /// <summary>
    /// Tests that the access token of a deleted account causes no errors. It stays valid for up to 15 minutes, but there is
    /// nothing left to find or change.
    /// </summary>
    [Fact]
    public async Task TokenOfDeletedAccount_Should_NotCauseErrors()
    {
        // Arrange
        using HttpClient client = fixture.Factory.CreateClient();
        (int userId, string email) = await AuthIntegrationFlows.RegisterUserAsync(client);
        string token = await AuthIntegrationFlows.LoginAndGetAccessAsync(client, email, AuthIntegrationFlows.DEFAULT_PASSWORD);
        object password = new { currentPassword = AuthIntegrationFlows.DEFAULT_PASSWORD };
        object newsletter = new { id = 1, sendOnWeekdays = new[] { "Monday" }, sendAtTimes = new[] { "09:00:00" }, isEnabled = false };
        Dictionary<string, object> bodies = new()
        {
            ["PUT /api/v1/users/{id:int}"] = new { id = userId, name = "Erika", email },
            ["PUT /api/v1/users/{id:int}/time-zone"] = new { timeZone = "Europe/Berlin" },
            ["POST /api/v1/users/{id:int}/deletions"] = password,
            ["POST /api/v1/users/{id:int}/email-verifications/confirmations"] = new { userId, code = 123456 },
            ["POST /api/v1/users/{id:int}/authenticator/setups"] = password,
            ["POST /api/v1/users/{id:int}/authenticator/activations"] = new { code = "123456" },
            ["POST /api/v1/users/{id:int}/authenticator/deactivations"] = new { currentPassword = AuthIntegrationFlows.DEFAULT_PASSWORD, code = "123456" },
            ["POST /api/v1/users/{id:int}/authenticator/recovery-codes"] = new { currentPassword = AuthIntegrationFlows.DEFAULT_PASSWORD, code = "123456" },
            ["POST /api/v1/users/{userId:int}/newsletter-subscriptions"] = newsletter,
            ["PUT /api/v1/users/{userId:int}/newsletter-subscriptions/{newsId:int}"] = newsletter,
            ["PATCH /api/v1/users/{userId:int}/newsletter-subscriptions/{newsId:int}"] = new { isEnabled = false },
            ["POST /api/v1/news/preview"] = new { keywords = "Klima" },
            ["POST /api/v1/auth/logout"] = new { },
        };
        Dictionary<string, HttpStatusCode> exceptions = new()
        {
            // Signing out always works.
            ["POST /api/v1/auth/logout"] = HttpStatusCode.NoContent,
            // No newsletters were deleted, because there are none.
            ["DELETE /api/v1/users/{userId:int}/newsletter-subscriptions"] = HttpStatusCode.OK,
            // Searching needs no data of the user. However, this API has no key for the news API.
            ["POST /api/v1/news/preview"] = HttpStatusCode.ServiceUnavailable,
        };
        Assert.Equal(HttpStatusCode.NoContent, await SendAsync(client, "POST", $"/api/v1/users/{userId}/deletions", token, password));

        // Act
        Dictionary<string, HttpStatusCode> results = [];
        foreach ((string method, string path, _, _) in GetEndpoints().Where(endpoint => !endpoint.IsPublic))
        {
            string endpoint = $"{method} {path}";
            string url = Regex.Replace(path, @"\{(id|userId)(:\w+)?\}", userId.ToString()).Replace("{newsId:int}", "1");
            string query = path == "/api/v1/users" ? $"?email={Uri.EscapeDataString(email)}" : "";
            results[endpoint] = await SendAsync(client, method, url + query, token, bodies.GetValueOrDefault(endpoint));
        }

        // Assert
        Assert.Empty(bodies.Keys.Concat(exceptions.Keys).Except(results.Keys));
        Assert.All(
            results,
            result => Assert.Equal(exceptions.GetValueOrDefault(result.Key, HttpStatusCode.NotFound), result.Value));
    }

    /// <summary>
    /// Tests that other websites cannot use the API by default, not even the address of the Hermes website. It forwards its
    /// requests and does not need this (F6).
    /// </summary>
    [Theory]
    [InlineData("https://localhost:7016")]
    [InlineData("http://localhost:5269")]
    [InlineData("https://attacker.example")]
    public async Task OtherWebsites_Should_HaveNoAccessByDefault(string origin)
    {
        using HttpClient client = fixture.Factory.CreateClient();
        using HttpRequestMessage preflight = new(HttpMethod.Options, "/api/v1/auth/login");
        preflight.Headers.Add("Origin", origin);
        preflight.Headers.Add("Access-Control-Request-Method", "POST");

        using HttpResponseMessage response = await client.SendAsync(preflight);

        Assert.False(response.Headers.Contains("Access-Control-Allow-Origin"));
    }

    private static async Task<HttpStatusCode> SendAsync(
        HttpClient client, string method, string url, string? token, object? body = null)
    {
        using HttpRequestMessage request = new(new HttpMethod(method), url);
        request.Content = body is null ? null : JsonContent.Create(body);
        if (token is not null)
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        using HttpResponseMessage response = await client.SendAsync(request);
        return response.StatusCode;
    }

    /// <summary>
    /// Returns all endpoints. The health checks accept every method ("*").
    /// </summary>
    private List<(string Method, string Path, bool IsPublic, bool HasRateLimit)> GetEndpoints() =>
        [.. from endpoint in fixture.Factory.Services.GetRequiredService<EndpointDataSource>().Endpoints.OfType<RouteEndpoint>()
            from method in endpoint.Metadata.GetMetadata<IHttpMethodMetadata>()?.HttpMethods ?? ["*"]
            select (
                method,
                "/" + endpoint.RoutePattern.RawText!.TrimStart('/'),
                endpoint.Metadata.GetMetadata<IAllowAnonymous>() is not null || endpoint.Metadata.GetMetadata<IAuthorizeData>() is null,
                endpoint.Metadata.GetMetadata<EnableRateLimitingAttribute>() is not null)];
}

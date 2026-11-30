using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Hermes.Api;
using Hermes.Application.Ports.Outbound.Persistence;
using Hermes.IntegrationTests.Auth;
using Hermes.IntegrationTests.Infrastructure;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;

namespace Hermes.IntegrationTests.ErrorHandling;

/// <summary>
/// Tests that all errors of the real API have the same format. Other tests check it for large and slow requests.
/// </summary>
[Trait("Integration", "Docker")]
[Collection(nameof(HermesIntegrationCollection))]
public sealed class ErrorFormatIntegrationTests(MySqlApiFixture fixture)
{
    private const string LOGIN = "/api/v1/auth/login";
    private const string CREDENTIALS = """{"email":"nobody@example.test","password":"wrong"}""";

    /// <summary>
    /// Tests errors that do not need an account: invalid values, invalid JSON, another format, a wrong password, no token,
    /// an unknown address, and the wrong method.
    /// </summary>
    [Theory]
    [InlineData("POST", LOGIN, "{}", "application/json", HttpStatusCode.BadRequest)]
    [InlineData("POST", LOGIN, "{", "application/json", HttpStatusCode.BadRequest)]
    [InlineData("POST", LOGIN, CREDENTIALS, "text/plain", HttpStatusCode.UnsupportedMediaType)]
    [InlineData("POST", LOGIN, CREDENTIALS, "application/json", HttpStatusCode.Unauthorized)]
    [InlineData("GET", "/api/v1/users/1", null, null, HttpStatusCode.Unauthorized)]
    [InlineData("GET", "/api/v1/unknown", null, null, HttpStatusCode.NotFound)]
    [InlineData("DELETE", LOGIN, null, null, HttpStatusCode.MethodNotAllowed)]
    public async Task Errors_have_the_same_format(
        string method, string path, string? body, string? contentType, HttpStatusCode expected)
    {
        // Arrange
        using HttpClient client = fixture.Factory.CreateClient();
        using HttpRequestMessage request = new(new HttpMethod(method), path);
        request.Content = body is null ? null : new StringContent(body, Encoding.UTF8, contentType!);

        // Act
        using HttpResponseMessage response = await client.SendAsync(request);

        // Assert
        await ErrorFormat.AssertAsync(expected, response);
    }

    /// <summary>
    /// Tests that invalid values and invalid JSON return the same type and title.
    /// </summary>
    [Fact]
    public async Task Invalid_values_look_like_invalid_json()
    {
        // Arrange
        using HttpClient client = fixture.Factory.CreateClient();
        using StringContent invalidValues = new("{}", Encoding.UTF8, "application/json");
        using StringContent invalidJson = new("{", Encoding.UTF8, "application/json");

        // Act
        using HttpResponseMessage values = await client.PostAsync(LOGIN, invalidValues);
        using HttpResponseMessage json = await client.PostAsync(LOGIN, invalidJson);

        // Assert
        JsonElement valuesProblem = await ErrorFormat.AssertAsync(HttpStatusCode.BadRequest, values);
        JsonElement jsonProblem = await ErrorFormat.AssertAsync(HttpStatusCode.BadRequest, json);
        Assert.Equal(
            (jsonProblem.GetProperty("type").GetString(), jsonProblem.GetProperty("title").GetString()),
            (valuesProblem.GetProperty("type").GetString(), valuesProblem.GetProperty("title").GetString()));
        Assert.True(valuesProblem.GetProperty("errors").TryGetProperty("Email", out _));
    }

    [Fact]
    public async Task Error_for_data_of_another_user_has_the_same_format()
    {
        // Arrange
        using HttpClient client = fixture.Factory.CreateClient();
        (int otherUserId, _) = await AuthIntegrationFlows.RegisterUserAsync(client);
        (_, string email) = await AuthIntegrationFlows.RegisterUserAsync(client);
        string token = await AuthIntegrationFlows.LoginAndGetAccessAsync(client, email, AuthIntegrationFlows.DEFAULT_PASSWORD);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

        // Act
        using HttpResponseMessage response = await client.GetAsync($"/api/v1/users/{otherUserId}");

        // Assert
        await ErrorFormat.AssertAsync(HttpStatusCode.Forbidden, response);
    }

    [Fact]
    public async Task Error_after_too_many_requests_has_the_same_format()
    {
        // Arrange
        const int MAX_LOGINS_PER_MINUTE = 8;
        await using WebApplicationFactory<ApiWebApplicationMarker> api = fixture.Factory.WithWebHostBuilder(builder =>
            builder.UseSetting("RateLimiting:Enabled", "true"));
        using HttpClient client = api.CreateClient();
        for (int i = 0; i < MAX_LOGINS_PER_MINUTE; i++)
        {
            using HttpResponseMessage allowed = await AuthIntegrationFlows.LoginResponseAsync(client, "nobody@example.test", "wrong");
            Assert.Equal(HttpStatusCode.Unauthorized, allowed.StatusCode);
        }

        // Act
        using HttpResponseMessage response = await AuthIntegrationFlows.LoginResponseAsync(client, "nobody@example.test", "wrong");

        // Assert
        await ErrorFormat.AssertAsync(HttpStatusCode.TooManyRequests, response);
    }

    [Fact]
    public async Task Unexpected_error_has_the_same_format_without_details()
    {
        // Arrange
        await using WebApplicationFactory<ApiWebApplicationMarker> api = fixture.Factory.WithWebHostBuilder(builder =>
            builder.ConfigureTestServices(services =>
                services.AddScoped<IUserAuthStore>(_ => throw new InvalidOperationException("secret detail"))));
        using HttpClient client = api.CreateClient();
        using StringContent credentials = new(CREDENTIALS, Encoding.UTF8, "application/json");

        // Act
        using HttpResponseMessage response = await client.PostAsync(LOGIN, credentials);

        // Assert
        await ErrorFormat.AssertAsync(HttpStatusCode.InternalServerError, response);
        Assert.DoesNotContain("secret detail", await response.Content.ReadAsStringAsync());
    }
}

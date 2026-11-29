using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Hermes.Api;
using Hermes.Infrastructure.Adapters.Outbound.External.NewsApi.Client;
using Hermes.IntegrationTests.Auth;
using Hermes.IntegrationTests.Infrastructure;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http.Timeouts;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;

namespace Hermes.IntegrationTests.ErrorHandling;

/// <summary>
/// Verifies what the real API returns when a request exceeds its time limit (L29).
/// </summary>
[Trait("Integration", "Docker")]
[Collection(nameof(HermesIntegrationCollection))]
public sealed class RequestTimeoutIntegrationTests(MySqlApiFixture fixture)
{
    /// <summary>
    /// Tests that the API returns 504 with a description. If the exception handler handled the timeout, the API would return
    /// an empty 499 as if the client had closed the connection. The test uses a live search that gets no answer, and only
    /// shortens the time limit.
    /// </summary>
    [Fact]
    public async Task Request_Should_Return504WithProblem_When_TimeLimitIsExceeded()
    {
        // Arrange
        using FakeNewsApi newsApi = new() { Release = new TaskCompletionSource().Task };
        await using WebApplicationFactory<ApiWebApplicationMarker> api = fixture.Factory.WithWebHostBuilder(builder =>
        {
            builder.UseSetting("NewsApi:Key", "test-key");
            builder.ConfigureTestServices(services =>
            {
                services.AddHttpClient(nameof(NewsApiClient)).ConfigurePrimaryHttpMessageHandler(() => newsApi);
                services.PostConfigure<RequestTimeoutOptions>(options => options.DefaultPolicy = new RequestTimeoutPolicy
                {
                    Timeout = TimeSpan.FromSeconds(2),
                    WriteTimeoutResponse = options.DefaultPolicy!.WriteTimeoutResponse
                });
            });
        });
        using HttpClient client = api.CreateClient();
        (_, string email) = await AuthIntegrationFlows.RegisterUserAsync(client);
        string token = await AuthIntegrationFlows.LoginAndGetAccessAsync(client, email, AuthIntegrationFlows.DEFAULT_PASSWORD);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

        // Act
        using HttpResponseMessage response = await client.PostAsJsonAsync("/api/v1/news/preview", new { keywords = "energie" });

        // Assert
        Assert.Equal(HttpStatusCode.GatewayTimeout, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        JsonElement problem = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("The server took too long to respond.", problem.GetProperty("detail").GetString());
    }
}

using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Hermes.Api;
using Hermes.Application.Options.External;
using Hermes.Infrastructure.Adapters.Outbound.External.NewsDataIo.Client;
using Hermes.Infrastructure.Adapters.Outbound.Persistence.Data;
using Hermes.IntegrationTests.Auth;
using Hermes.IntegrationTests.Infrastructure;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http.Timeouts;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace Hermes.IntegrationTests.News;

/// <summary>
/// Verifies with the real API and MySQL that live searches only return made-up articles in demo mode, and then mark them
/// (M24). Only the network access of the news API client is replaced.
/// </summary>
[Trait("Integration", "Docker")]
[Collection(nameof(HermesIntegrationCollection))]
public sealed class NewsPreviewResultIntegrationTests(MySqlApiFixture fixture) : IAsyncLifetime
{
    private readonly FakeNewsApi _newsApi = new();
    private WebApplicationFactory<ApiWebApplicationMarker>? _api;

    public enum NewsApiProblem
    {
        NoKey,
        KeyRejected,
        Unreachable,
        NoAnswer
    }

    public async Task InitializeAsync()
    {
        await using HermesDbContext db = CreateDbContext();
        await db.NewsApiUsage.ExecuteDeleteAsync();
    }

    public async Task DisposeAsync()
    {
        if (_api is not null)
            await _api.DisposeAsync();
        _newsApi.Dispose();
    }

    /// <summary>
    /// Tests that the API reports a problem with the news API instead of returning articles. Once the news API works
    /// again, the same search does too.
    /// </summary>
    [Theory]
    [InlineData(NewsApiProblem.NoKey)]
    [InlineData(NewsApiProblem.KeyRejected)]
    [InlineData(NewsApiProblem.Unreachable)]
    [InlineData(NewsApiProblem.NoAnswer)]
    public async Task Preview_Should_Return503_When_NewsApiCannotBeUsed(NewsApiProblem problem)
    {
        // Arrange: short waiting times, so the test does not take as long as a real outage
        HttpClient client = await CreateSignedInClientAsync(
            ("NewsDataIo:Key", problem == NewsApiProblem.NoKey ? " " : "test-key"),
            ("HttpResilience:MaxRetryAttempts", "1"),
            ("HttpResilience:BaseDelayMilliseconds", "100"),
            ("HttpResilience:AttemptTimeoutSeconds", "1"),
            ("HttpResilience:TotalRequestTimeoutSeconds", "5"));
        _newsApi.IsFailing = problem == NewsApiProblem.KeyRejected;
        _newsApi.IsUnreachable = problem == NewsApiProblem.Unreachable;
        _newsApi.Release = problem == NewsApiProblem.NoAnswer ? new TaskCompletionSource().Task : Task.CompletedTask;

        // Act & Assert 1: the API reports the problem
        using HttpResponseMessage response = await SearchAsync(client, new { keywords = "energie" });
        await AssertProblemAsync(response, HttpStatusCode.ServiceUnavailable, "https://hermes.dev/problems/news-search-unavailable");
        if (problem == NewsApiProblem.NoKey)
        {
            Assert.Equal(0, _newsApi.RequestCount);
            return;
        }

        // Act & Assert 2: the news API works again
        _newsApi.IsFailing = _newsApi.IsUnreachable = false;
        _newsApi.Release = Task.CompletedTask;
        JsonElement article = Assert.Single(await GetArticlesAsync(client, new { keywords = "energie" }));
        Assert.Equal(FakeNewsApi.ARTICLE_TITLE, article.GetProperty("title").GetString());
        Assert.False(article.GetProperty("isDemo").GetBoolean());
    }

    /// <summary>
    /// Tests that the API stops waiting for the news API well before its own request timeout. Otherwise, it would return an
    /// empty response instead of the problem, and the failure would not be in the log.
    /// </summary>
    [Fact]
    public void NewsApiTimeout_Should_BeShorterThanRequestTimeout()
    {
        HttpResilienceOptions newsApi = fixture.Factory.Services.GetRequiredService<IOptions<HttpResilienceOptions>>().Value;
        RequestTimeoutOptions requests = fixture.Factory.Services.GetRequiredService<IOptions<RequestTimeoutOptions>>().Value;

        Assert.True(TimeSpan.FromSeconds(newsApi.TotalRequestTimeoutSeconds + 5) <= requests.DefaultPolicy!.Timeout);
    }

    /// <summary>
    /// Tests that a search without results returns an empty list.
    /// </summary>
    [Fact]
    public async Task Preview_Should_ReturnEmptyList_When_NothingWasFound()
    {
        // Arrange
        _newsApi.IsEmpty = true;
        HttpClient client = await CreateSignedInClientAsync();

        // Act & Assert
        Assert.Empty(await GetArticlesAsync(client, new { keywords = "energie" }));
        Assert.Equal(1, _newsApi.RequestCount);
    }

    /// <summary>
    /// Tests that a search without a keyword, category, or country sends no request. The news API would reject it, even if
    /// a language is selected, and it would count towards the daily limit.
    /// </summary>
    [Fact]
    public async Task Preview_Should_Return400WithoutRequest_When_FilterIsMissing()
    {
        // Arrange
        HttpClient client = await CreateSignedInClientAsync();

        // Act & Assert
        foreach (object filters in new object[] { new { }, new { languages = new[] { "German" } }, new { keywords = " ,; " } })
        {
            using HttpResponseMessage response = await SearchAsync(client, filters);
            await AssertProblemAsync(response, HttpStatusCode.BadRequest, "https://hermes.dev/problems/news-search-filter-required");
        }

        Assert.Equal(0, _newsApi.RequestCount);
        Assert.Equal(0, await CountUsageAsync());
    }

    /// <summary>
    /// Tests that demo mode only returns marked articles without links. It never uses the news API, even if there is a key,
    /// so it has no daily limit.
    /// </summary>
    [Theory]
    [InlineData("")]
    [InlineData("test-key")]
    public async Task Preview_Should_OnlyReturnMarkedArticles_When_DemoModeIsOn(string key)
    {
        // Arrange
        HttpClient client = await CreateSignedInClientAsync(
            ("NewsDataIo:DemoMode", "true"),
            ("NewsDataIo:Key", key),
            ("NewsDataIo:MaxDailyPreviewRequestsPerUser", "1"));

        // Act & Assert
        for (int i = 0; i < 2; i++)
        {
            List<JsonElement> articles = await GetArticlesAsync(client, new { keywords = $"energie{i}" });
            Assert.NotEmpty(articles);
            Assert.All(articles, article =>
            {
                Assert.True(article.GetProperty("isDemo").GetBoolean());
                Assert.StartsWith("Demo: ", article.GetProperty("title").GetString());
                Assert.Contains($"energie{i}", article.GetProperty("title").GetString());
                Assert.Equal(JsonValueKind.Null, article.GetProperty("link").ValueKind);
                Assert.Equal(JsonValueKind.Null, article.GetProperty("imageUrl").ValueKind);
            });
        }

        Assert.Equal(0, _newsApi.RequestCount);
        Assert.Equal(0, await CountUsageAsync());
    }

    private async Task<HttpClient> CreateSignedInClientAsync(params (string Key, string Value)[] settings)
    {
        _api = fixture.Factory.WithWebHostBuilder(builder =>
        {
            builder.UseSetting("NewsDataIo:Key", "test-key");
            foreach ((string key, string value) in settings)
                builder.UseSetting(key, value);
            builder.ConfigureTestServices(services =>
                services.AddHttpClient(nameof(NewsDataIoClient)).ConfigurePrimaryHttpMessageHandler(() => _newsApi));
        });

        HttpClient client = _api.CreateClient();
        (_, string email) = await AuthIntegrationFlows.RegisterUserAsync(client);
        string token = await AuthIntegrationFlows.LoginAndGetAccessAsync(client, email, AuthIntegrationFlows.DEFAULT_PASSWORD);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return client;
    }

    private static Task<HttpResponseMessage> SearchAsync(HttpClient client, object filters) =>
        client.PostAsJsonAsync("/api/v1/news/preview", filters);

    private static async Task<List<JsonElement>> GetArticlesAsync(HttpClient client, object filters)
    {
        using HttpResponseMessage response = await SearchAsync(client, filters);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<List<JsonElement>>())!;
    }

    private static async Task AssertProblemAsync(HttpResponseMessage response, HttpStatusCode statusCode, string type)
    {
        Assert.Equal(statusCode, response.StatusCode);
        Assert.Equal(type, (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("type").GetString());
    }

    private async Task<int> CountUsageAsync()
    {
        await using HermesDbContext db = CreateDbContext();
        return await db.NewsApiUsage.CountAsync();
    }

    private HermesDbContext CreateDbContext() =>
        new(new DbContextOptionsBuilder<HermesDbContext>()
            .UseMySql(fixture.ConnectionString, HermesMySqlServerVersionConstants.PinnedMysql84)
            .Options);
}

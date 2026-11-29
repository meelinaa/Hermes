using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Hermes.Api;
using Hermes.Application.Ports.Inbound;
using Hermes.Application.Ports.Outbound.Persistence;
using Hermes.Domain.Entities;
using Hermes.Domain.Exceptions;
using Hermes.Domain.ValueObjects;
using Hermes.Infrastructure.Adapters.Outbound.External.NewsDataIo.Client;
using Hermes.Infrastructure.Adapters.Outbound.Persistence.Data;
using Hermes.IntegrationTests.Auth;
using Hermes.IntegrationTests.Infrastructure;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;

namespace Hermes.IntegrationTests.News;

/// <summary>
/// Verifies with the real API and MySQL that live searches cannot use up the daily limit of the news API (H7). Only the
/// network access of the news API client is replaced. The clock stands still, so no test runs across midnight.
/// </summary>
[Trait("Integration", "Docker")]
[Collection(nameof(HermesIntegrationCollection))]
public sealed class NewsPreviewLimitIntegrationTests(MySqlApiFixture fixture) : IAsyncLifetime
{
    private readonly FakeNewsApi _newsApi = new();
    private readonly FakeTimeProvider _time = new(DateTimeOffset.UtcNow);
    private readonly List<WebApplicationFactory<ApiWebApplicationMarker>> _apis = [];

    private DateOnly Today => DateOnly.FromDateTime(_time.GetUtcNow().UtcDateTime);

    public async Task InitializeAsync()
    {
        await using HermesDbContext db = CreateDbContext();
        await db.NewsApiUsage.ExecuteDeleteAsync();
    }

    public async Task DisposeAsync()
    {
        foreach (WebApplicationFactory<ApiWebApplicationMarker> api in _apis)
            await api.DisposeAsync();
        _newsApi.Dispose();
    }

    /// <summary>
    /// Tests the default limit of 10 searches per user. After that, the API returns 429 with the time until the next day.
    /// Rejected and repeated searches do not count, and other users can still search.
    /// </summary>
    [Fact]
    public async Task Preview_Should_Return429_When_UserReachesDailyLimit()
    {
        // Arrange
        WebApplicationFactory<ApiWebApplicationMarker> api = CreateApi();
        (HttpClient client, int userId) = await CreateSignedInClientAsync(api);
        (HttpClient otherClient, int otherUserId) = await CreateSignedInClientAsync(api);

        // Act & Assert 1: 10 searches are allowed
        for (int i = 1; i <= 10; i++)
            Assert.Equal(HttpStatusCode.OK, await SearchAsync(client, $"search{i}"));

        using HttpResponseMessage rejected = await client.PostAsJsonAsync("/api/v1/news/preview", new { keywords = "search11" });
        JsonElement problem = await rejected.Content.ReadFromJsonAsync<JsonElement>();
        DateTime now = _time.GetUtcNow().UtcDateTime;
        Assert.Equal(HttpStatusCode.TooManyRequests, rejected.StatusCode);
        Assert.Equal("https://hermes.dev/problems/news-preview-limit-reached", problem.GetProperty("type").GetString());
        Assert.Equal(Math.Ceiling((now.Date.AddDays(1) - now).TotalSeconds), rejected.Headers.RetryAfter?.Delta?.TotalSeconds);

        // Act & Assert 2: repeating a search still works, and another user can start a new one
        Assert.Equal(HttpStatusCode.OK, await SearchAsync(client, "search1"));
        Assert.Equal(HttpStatusCode.OK, await SearchAsync(otherClient, "search1"));
        Assert.Equal(HttpStatusCode.OK, await SearchAsync(otherClient, "search11"));
        Assert.Equal(11, _newsApi.RequestCount);
        Assert.Equal(
            new Dictionary<string, int> { [$"user:{userId}"] = 10, [$"user:{otherUserId}"] = 1, ["preview"] = 11, ["total"] = 11 },
            await GetUsageAsync(Today));
    }

    /// <summary>
    /// Tests that several accounts together cannot use the requests reserved for newsletters. Newsletters stop at the total
    /// limit. Live searches work again the next day, and counters from two days ago are deleted.
    /// </summary>
    [Fact]
    public async Task Preview_Should_LeaveRequestsForNewsletters_When_SeveralAccountsSearch()
    {
        // Arrange: 2 of 5 requests are for live searches
        WebApplicationFactory<ApiWebApplicationMarker> api = CreateApi(total: 5, previews: 2, perUser: 1);
        List<HttpClient> clients = [];
        for (int i = 0; i < 4; i++)
            clients.Add((await CreateSignedInClientAsync(api)).Client);

        // Act & Assert 1: only two of four accounts can search, but newsletters still work
        List<HttpStatusCode> searches = [];
        for (int i = 0; i < clients.Count; i++)
            searches.Add(await SearchAsync(clients[i], $"account{i}"));
        Assert.Equal([HttpStatusCode.OK, HttpStatusCode.OK, HttpStatusCode.TooManyRequests, HttpStatusCode.TooManyRequests], searches);

        for (int i = 0; i < 3; i++)
            await FetchNewsletterArticlesAsync(api);
        await Assert.ThrowsAsync<DailyQuotaExceededException>(() => FetchNewsletterArticlesAsync(api));
        Assert.Equal(5, _newsApi.RequestCount);
        DateOnly firstDay = Today;
        Assert.Equal((2, 5), (await GetUsageAsync(firstDay) is var usage ? (usage["preview"], usage["total"]) : default));

        // Act & Assert 2: the next day starts at zero, and the first day is kept until the day after
        _time.Advance(TimeSpan.FromDays(1));
        Assert.Equal(HttpStatusCode.OK, await SearchAsync(clients[3], "next day"));
        Assert.Equal(1, (await GetUsageAsync(Today))["total"]);
        Assert.NotEmpty(await GetUsageAsync(firstDay));

        _time.Advance(TimeSpan.FromDays(1));
        await FetchNewsletterArticlesAsync(api);
        Assert.Empty(await GetUsageAsync(firstDay));
    }

    /// <summary>
    /// Tests that a user cannot get around the limit with parallel searches.
    /// </summary>
    [Fact]
    public async Task Preview_Should_AllowExactlyTheLimit_When_UserSearchesInParallel()
    {
        // Arrange
        (HttpClient client, int userId) = await CreateSignedInClientAsync(CreateApi());

        // Act
        HttpStatusCode[] results = await Task.WhenAll(Enumerable.Range(0, 30).Select(i => SearchAsync(client, $"parallel{i}")));

        // Assert
        Assert.Equal(10, results.Count(status => status == HttpStatusCode.OK));
        Assert.Equal(20, results.Count(status => status == HttpStatusCode.TooManyRequests));
        Assert.Equal(10, _newsApi.RequestCount);
        Assert.Equal(10, (await GetUsageAsync(Today))[$"user:{userId}"]);
    }

    /// <summary>
    /// Tests the additional limit of 30 searches per minute and IP address. It applies before the API checks who is signed in.
    /// </summary>
    [Fact]
    public async Task Preview_Should_Return429_When_TooManyRequestsComeFromOneAddress()
    {
        // Arrange
        using HttpClient client = CreateApi(rateLimiting: true).CreateClient();

        // Act
        List<HttpStatusCode> results = [];
        for (int i = 0; i < 31; i++)
            results.Add(await SearchAsync(client, "search"));

        // Assert
        Assert.All(results.Take(30), status => Assert.Equal(HttpStatusCode.Unauthorized, status));
        Assert.Equal(HttpStatusCode.TooManyRequests, results[^1]);
    }

    /// <summary>
    /// Tests that live searches and newsletters never exceed a limit when they run at the same time, and that the counters
    /// match the allowed requests. There must be no deadlock either, because it would throw an exception.
    /// </summary>
    [Fact]
    public async Task TryReserveRequestAsync_Should_NeverExceedLimits_When_RequestsRunInParallel()
    {
        for (int round = 0; round < 5; round++)
        {
            // Arrange: 6 users with 8 searches each and 25 newsletters, all started at the same time
            DateOnly day = Today.AddDays(round);
            TaskCompletionSource start = new(TaskCreationOptions.RunContinuationsAsynchronously);
            NewsApiUsageLimit total = NewsApiUsageLimit.Total(30);
            List<Task<(int UserId, bool IsAllowed)>> requests =
            [
                .. Enumerable.Range(0, 48).Select(i => ReserveAsync(
                    i % 6 + 1, start.Task, day, [NewsApiUsageLimit.PreviewsOfUser(new UserId(i % 6 + 1), 4), NewsApiUsageLimit.Previews(15), total])),
                .. Enumerable.Range(0, 25).Select(_ => ReserveAsync(0, start.Task, day, [total]))
            ];

            // Act
            start.SetResult();
            (int UserId, bool IsAllowed)[] results = await Task.WhenAll(requests);

            // Assert
            List<int> allowed = [.. results.Where(result => result.IsAllowed).Select(result => result.UserId)];
            Dictionary<string, int> usage = await GetUsageAsync(day);
            Assert.Equal(30, allowed.Count);
            Assert.Equal(allowed.Count, usage["total"]);
            Assert.Equal(allowed.Count(userId => userId > 0), usage.GetValueOrDefault("preview"));
            Assert.True(usage.GetValueOrDefault("preview") <= 15);
            for (int userId = 1; userId <= 6; userId++)
            {
                Assert.Equal(allowed.Count(id => id == userId), usage.GetValueOrDefault($"user:{userId}"));
                Assert.True(usage.GetValueOrDefault($"user:{userId}") <= 4);
            }
        }
    }

    private WebApplicationFactory<ApiWebApplicationMarker> CreateApi(
        int total = 100, int previews = 30, int perUser = 10, bool rateLimiting = false)
    {
        WebApplicationFactory<ApiWebApplicationMarker> api = fixture.Factory.WithWebHostBuilder(builder =>
        {
            builder.UseSetting("RateLimiting:Enabled", rateLimiting.ToString());
            builder.UseSetting("NewsDataIo:Key", "test-key");
            builder.UseSetting("NewsDataIo:MaxDailyRequests", total.ToString());
            builder.UseSetting("NewsDataIo:MaxDailyPreviewRequests", previews.ToString());
            builder.UseSetting("NewsDataIo:MaxDailyPreviewRequestsPerUser", perUser.ToString());
            builder.ConfigureTestServices(services =>
            {
                services.AddSingleton<TimeProvider>(_time);
                services.AddHttpClient(nameof(NewsDataIoClient)).ConfigurePrimaryHttpMessageHandler(() => _newsApi);
            });
        });
        _apis.Add(api);
        return api;
    }

    private static async Task<(HttpClient Client, int UserId)> CreateSignedInClientAsync(WebApplicationFactory<ApiWebApplicationMarker> api)
    {
        HttpClient client = api.CreateClient();
        (int userId, string email) = await AuthIntegrationFlows.RegisterUserAsync(client);
        string token = await AuthIntegrationFlows.LoginAndGetAccessAsync(client, email, AuthIntegrationFlows.DEFAULT_PASSWORD);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return (client, userId);
    }

    private static async Task<HttpStatusCode> SearchAsync(HttpClient client, string keywords)
    {
        using HttpResponseMessage response = await client.PostAsJsonAsync("/api/v1/news/preview", new { keywords });
        return response.StatusCode;
    }

    /// <summary>
    /// Fetches articles like the worker does for a newsletter. The worker tests check this with the real worker.
    /// </summary>
    private static async Task FetchNewsletterArticlesAsync(WebApplicationFactory<ApiWebApplicationMarker> api)
    {
        NewsletterSubscription subscription = NewsletterSubscription.CreateForUser(new UserId(1));
        subscription.UpdateFilters(["newsletter"], null, null, null);
        await using AsyncServiceScope scope = api.Services.CreateAsyncScope();
        Assert.Single(await scope.ServiceProvider.GetRequiredService<IArticleFetchingService>().FetchArticlesForSubscriptionAsync(subscription));
    }

    private async Task<(int UserId, bool IsAllowed)> ReserveAsync(int userId, Task start, DateOnly day, NewsApiUsageLimit[] limits)
    {
        await using AsyncServiceScope scope = fixture.Factory.Services.CreateAsyncScope();
        INewsApiUsageStore usage = scope.ServiceProvider.GetRequiredService<INewsApiUsageStore>();
        await start;
        return (userId, await usage.TryReserveRequestAsync(day, limits));
    }

    private async Task<Dictionary<string, int>> GetUsageAsync(DateOnly day)
    {
        await using HermesDbContext db = CreateDbContext();
        return await db.NewsApiUsage.AsNoTracking().Where(usage => usage.Day == day).ToDictionaryAsync(usage => usage.Scope, usage => usage.Requests);
    }

    private HermesDbContext CreateDbContext() =>
        new(new DbContextOptionsBuilder<HermesDbContext>()
            .UseMySql(fixture.ConnectionString, HermesMySqlServerVersionConstants.PinnedMysql84)
            .Options);
}

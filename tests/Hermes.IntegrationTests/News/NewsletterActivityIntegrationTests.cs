using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Hermes.Api;
using Hermes.Application.Options.Common;
using Hermes.Domain.Entities;
using Hermes.Domain.Enums;
using Hermes.Domain.ValueObjects;
using Hermes.Infrastructure.Adapters.Outbound.External.NewsApi.Client;
using Hermes.Infrastructure.Adapters.Outbound.Persistence.Data;
using Hermes.IntegrationTests.Infrastructure;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace Hermes.IntegrationTests.News;

/// <summary>
/// The delivery history and the preview of a newsletter with the real API and MySQL. Only the network access of the news
/// API client is replaced.
/// </summary>
[Trait("Integration", "Docker")]
[Collection(nameof(HermesIntegrationCollection))]
public sealed class NewsletterActivityIntegrationTests(MySqlApiFixture fixture) : IAsyncLifetime
{
    private readonly FakeNewsApi _newsApi = new();
    private WebApplicationFactory<ApiWebApplicationMarker> _api = null!;

    public Task InitializeAsync()
    {
        _api = fixture.Factory.WithWebHostBuilder(builder =>
        {
            builder.UseSetting("NewsApi:Key", "test-key");
            builder.ConfigureTestServices(services =>
                services.AddHttpClient(nameof(NewsApiClient)).ConfigurePrimaryHttpMessageHandler(() => _newsApi));
        });
        return Task.CompletedTask;
    }

    public async Task DisposeAsync()
    {
        await _api.DisposeAsync();
        _newsApi.Dispose();
    }

    /// <summary>
    /// Only the deliveries of this newsletter appear, the latest planned time first and in pages. Times are in UTC.
    /// </summary>
    [Fact]
    public async Task History_Should_ShowDeliveriesOfThisNewsletter_LatestFirst()
    {
        // Arrange
        (HttpClient client, int userId) = await SignInAsync();
        int newsletterId = await CreateNewsletterAsync(client, userId);
        int otherNewsletterId = await CreateNewsletterAsync(client, userId);
        (_, int otherUserId) = await SignInAsync();
        DateTime monday = new(2026, 11, 30, 7, 0, 0, DateTimeKind.Utc);
        await AddDeliveriesAsync(
            Delivery(userId, newsletterId, monday, log => log.MarkAsSent(monday.AddSeconds(12))),
            Delivery(userId, newsletterId, monday.AddDays(2), log => log.MarkAsSkipped()),
            Delivery(userId, newsletterId, monday.AddDays(1), log => log.MarkAsFailed("smtp: 550 secret details")),
            Delivery(userId, otherNewsletterId, monday.AddDays(3), log => log.MarkAsSent(monday.AddDays(3))),
            // Cannot happen, but the history must not show it: the newsletter belongs to somebody else.
            Delivery(otherUserId, newsletterId, monday.AddDays(4), log => log.MarkAsSent(monday.AddDays(4))));

        // Act
        JsonElement first = await GetJsonAsync(client, $"/api/v1/users/{userId}/newsletter-subscriptions/{newsletterId}/deliveries?page=1&pageSize=2");
        JsonElement second = await GetJsonAsync(client, $"/api/v1/users/{userId}/newsletter-subscriptions/{newsletterId}/deliveries?page=2&pageSize=2");

        // Assert
        Assert.Equal(
            ["2026-12-02T07:00:00Z Skipped 0", "2026-12-01T07:00:00Z Failed 1"],
            first.GetProperty("items").EnumerateArray().Select(Describe));
        Assert.True(first.GetProperty("hasNextPage").GetBoolean());
        JsonElement sent = Assert.Single(second.GetProperty("items").EnumerateArray());
        Assert.Equal("2026-11-30T07:00:00Z Sent 0", Describe(sent));
        Assert.Equal("2026-11-30T07:00:12Z", sent.GetProperty("sentAtUtc").GetString());
        Assert.False(second.GetProperty("hasNextPage").GetBoolean());

        // The reasons of failures can contain details of the mail server.
        Assert.DoesNotContain("secret", first.GetRawText(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task History_Should_BeEmpty_When_NothingWasDueYet()
    {
        (HttpClient client, int userId) = await SignInAsync();
        int newsletterId = await CreateNewsletterAsync(client, userId);

        JsonElement page = await GetJsonAsync(client, $"/api/v1/users/{userId}/newsletter-subscriptions/{newsletterId}/deliveries");

        Assert.Empty(page.GetProperty("items").EnumerateArray());
        Assert.False(page.GetProperty("hasNextPage").GetBoolean());
    }

    /// <summary>
    /// The ID of a newsletter of somebody else is unknown, and the address of somebody else is not allowed.
    /// </summary>
    [Fact]
    public async Task History_and_preview_Should_OnlyWorkForOwnNewsletters()
    {
        // Arrange
        (HttpClient owner, int ownerId) = await SignInAsync();
        int newsletterId = await CreateNewsletterAsync(owner, ownerId);
        (HttpClient other, int otherId) = await SignInAsync();

        // Act & Assert
        foreach (string action in new[] { "deliveries", "preview" })
        {
            using HttpResponseMessage unknown = await other.GetAsync($"/api/v1/users/{otherId}/newsletter-subscriptions/{newsletterId}/{action}");
            Assert.Equal(HttpStatusCode.NotFound, unknown.StatusCode);
            using HttpResponseMessage forbidden = await other.GetAsync($"/api/v1/users/{ownerId}/newsletter-subscriptions/{newsletterId}/{action}");
            Assert.Equal(HttpStatusCode.Forbidden, forbidden.StatusCode);
        }

        Assert.Equal(0, _newsApi.RequestCount);
    }

    /// <summary>
    /// Larger pages are reduced to the largest allowed size, like the list of newsletters.
    /// </summary>
    [Fact]
    public async Task History_Should_LimitPageSize()
    {
        (HttpClient client, int userId) = await SignInAsync();
        int newsletterId = await CreateNewsletterAsync(client, userId);
        int largest = _api.Services.GetRequiredService<IOptions<PaginationOptions>>().Value.MaxPageSize;

        JsonElement page = await GetJsonAsync(client, $"/api/v1/users/{userId}/newsletter-subscriptions/{newsletterId}/deliveries?pageSize={largest + 1}");

        Assert.Equal(largest, page.GetProperty("pageSize").GetInt32());
    }

    [Theory]
    [InlineData("page=0")]
    [InlineData("pageSize=0")]
    public async Task History_Should_Return400_When_PageIsInvalid(string query)
    {
        (HttpClient client, int userId) = await SignInAsync();
        int newsletterId = await CreateNewsletterAsync(client, userId);

        using HttpResponseMessage response = await client.GetAsync($"/api/v1/users/{userId}/newsletter-subscriptions/{newsletterId}/deliveries?{query}");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    /// <summary>
    /// The preview searches with the filters of the newsletter and returns what the mail would contain now. It also works
    /// for paused newsletters, and it counts as a live search.
    /// </summary>
    [Fact]
    public async Task Preview_Should_ShowWhatTheMailWouldContainNow()
    {
        // Arrange
        (HttpClient client, int userId) = await SignInAsync();
        int newsletterId = await CreateNewsletterAsync(client, userId);

        // Act
        JsonElement preview = await GetJsonAsync(client, $"/api/v1/users/{userId}/newsletter-subscriptions/{newsletterId}/preview");

        // Assert
        Assert.StartsWith($"Hermes Newsletter (#{newsletterId}) — ", preview.GetProperty("subject").GetString());
        JsonElement article = Assert.Single(preview.GetProperty("articles").EnumerateArray());
        Assert.Equal(FakeNewsApi.ARTICLE_TITLE, article.GetProperty("title").GetString());
        Assert.Equal("https://news.example.com/1", article.GetProperty("url").GetString());
        Assert.Contains("q=klimawandel", _newsApi.LastUrl!.Query, StringComparison.Ordinal);
        Assert.Equal(1, _newsApi.RequestCount);
    }

    /// <summary>
    /// Without matching articles, no mail would be sent, and the preview says so with an empty list.
    /// </summary>
    [Fact]
    public async Task Preview_Should_HaveNoArticles_When_NothingMatches()
    {
        (HttpClient client, int userId) = await SignInAsync();
        int newsletterId = await CreateNewsletterAsync(client, userId);
        _newsApi.IsEmpty = true;

        JsonElement preview = await GetJsonAsync(client, $"/api/v1/users/{userId}/newsletter-subscriptions/{newsletterId}/preview");

        Assert.Empty(preview.GetProperty("articles").EnumerateArray());
    }

    private async Task<(HttpClient Client, int UserId)> SignInAsync()
    {
        HttpClient client = _api.CreateClient();
        (int userId, string email) = await AuthIntegrationFlows.RegisterUserAsync(client);
        string token = await AuthIntegrationFlows.LoginAndGetAccessAsync(client, email, AuthIntegrationFlows.DEFAULT_PASSWORD);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return (client, userId);
    }

    /// <summary>
    /// Creates a paused newsletter, which needs no verified address. Each one has its own keyword, so live searches of
    /// other tests do not come from the cache.
    /// </summary>
    private static async Task<int> CreateNewsletterAsync(HttpClient client, int userId)
    {
        using HttpResponseMessage response = await client.PostAsJsonAsync(
            $"/api/v1/users/{userId}/newsletter-subscriptions",
            new
            {
                keywords = new[] { "klimawandel" + Guid.NewGuid().ToString("N")[..8] },
                sendOnWeekdays = new[] { "Monday" },
                sendAtTimes = new[] { "08:00:00" },
                isEnabled = false,
            });
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("subscriptionId").GetInt32();
    }

    private static NotificationLog Delivery(int userId, int newsletterId, DateTime slotUtc, Action<NotificationLog> result)
    {
        NotificationLog log = NotificationLog.Create(new UserId(userId), DeliveryChannel.Email, slotUtc, new NewsletterId(newsletterId), slotUtc);
        result(log);
        return log;
    }

    private async Task AddDeliveriesAsync(params NotificationLog[] logs)
    {
        using IServiceScope scope = _api.Services.CreateScope();
        HermesDbContext db = scope.ServiceProvider.GetRequiredService<HermesDbContext>();
        db.NotificationLogs.AddRange(logs);
        await db.SaveChangesAsync();
    }

    private static async Task<JsonElement> GetJsonAsync(HttpClient client, string path)
    {
        using HttpResponseMessage response = await client.GetAsync(path);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return await response.Content.ReadFromJsonAsync<JsonElement>();
    }

    private static string Describe(JsonElement delivery) =>
        $"{delivery.GetProperty("scheduledAtUtc").GetString()} {delivery.GetProperty("status").GetString()} {delivery.GetProperty("failedAttempts").GetInt32()}";
}

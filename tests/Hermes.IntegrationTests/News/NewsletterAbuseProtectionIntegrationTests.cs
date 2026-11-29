using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Hermes.Api.Constants;
using Hermes.Domain.Entities;
using Hermes.Domain.Enums;
using Hermes.Domain.ValueObjects;
using Hermes.Infrastructure.Adapters.Outbound.Persistence.Data;
using Hermes.IntegrationTests.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Hermes.IntegrationTests.News;

/// <summary>
/// Verifies the protection against misusing Hermes for spam (H5): active subscriptions require a verified email address,
/// and the number of subscriptions and send times is limited.
/// </summary>
[Trait("Integration", "Docker")]
[Collection(nameof(HermesIntegrationCollection))]
public sealed class NewsletterAbuseProtectionIntegrationTests(MySqlApiFixture fixture)
{
    private static readonly JsonSerializerOptions _jsonWeb = new(JsonSerializerDefaults.Web);

    /// <summary>
    /// Tests that an unverified user cannot create an active subscription, and that nothing is stored.
    /// </summary>
    [Fact]
    public async Task Post_active_news_with_unverified_email_returns_Forbidden()
    {
        // Arrange
        using HttpClient client = fixture.Factory.CreateClient();
        (int userId, string email) = await AuthIntegrationFlows.RegisterUserAsync(client);
        await AuthorizeAsync(client, email);

        // Act
        using HttpResponseMessage response = await client.PostAsJsonAsync(SubscriptionsUrl(userId), CreatePayload(isEnabled: true), _jsonWeb);

        // Assert
        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Equal(HermesProblemTypeConstants.EMAIL_NOT_VERIFIED, await ReadProblemTypeAsync(response));
        Assert.Empty(await LoadSubscriptionsAsync(userId));
    }

    /// <summary>
    /// Tests the path of a new user: prepare a paused subscription, fail to activate it, verify the address, activate it.
    /// </summary>
    [Fact]
    public async Task Paused_news_can_be_prepared_before_verification_and_activated_afterwards()
    {
        // Arrange
        using HttpClient client = fixture.Factory.CreateClient();
        (int userId, string email) = await AuthIntegrationFlows.RegisterUserAsync(client);
        await AuthorizeAsync(client, email);
        using HttpResponseMessage created = await client.PostAsJsonAsync(SubscriptionsUrl(userId), CreatePayload(isEnabled: false), _jsonWeb);
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        int newsId = Assert.Single(await LoadSubscriptionsAsync(userId)).Id.Value;

        Task<HttpResponseMessage> ActivateAsync() =>
            client.PutAsJsonAsync($"{SubscriptionsUrl(userId)}/{newsId}", CreatePayload(isEnabled: true, id: newsId), _jsonWeb);

        // Act & Assert: not possible before verification
        using HttpResponseMessage beforeVerification = await ActivateAsync();
        Assert.Equal(HttpStatusCode.Forbidden, beforeVerification.StatusCode);
        Assert.Equal(HermesProblemTypeConstants.EMAIL_NOT_VERIFIED, await ReadProblemTypeAsync(beforeVerification));
        Assert.False(Assert.Single(await LoadSubscriptionsAsync(userId)).IsEnabled);

        // Act & Assert: possible after verification
        await fixture.MarkEmailVerifiedAsync(userId);
        using HttpResponseMessage afterVerification = await ActivateAsync();
        Assert.Equal(HttpStatusCode.NoContent, afterVerification.StatusCode);
        Assert.True(Assert.Single(await LoadSubscriptionsAsync(userId)).IsEnabled);
    }

    /// <summary>
    /// Tests that the subscription limit also holds for parallel requests. Without locking, all requests would count
    /// the same number of existing subscriptions and all of them would be stored.
    /// </summary>
    [Fact]
    public async Task Post_news_in_parallel_never_exceeds_the_subscription_limit()
    {
        // Arrange
        const int REQUEST_COUNT = 3 * NewsletterSubscription.MAX_SUBSCRIPTIONS_PER_USER;
        using HttpClient client = fixture.Factory.CreateClient();
        (int userId, string email) = await AuthIntegrationFlows.RegisterVerifiedUserAsync(client, fixture);
        await AuthorizeAsync(client, email);

        // Act
        HttpResponseMessage[] responses = await Task.WhenAll(Enumerable.Range(0, REQUEST_COUNT)
            .Select(_ => client.PostAsJsonAsync(SubscriptionsUrl(userId), CreatePayload(isEnabled: true), _jsonWeb)));

        // Assert
        HttpResponseMessage[] rejected = responses.Where(r => r.StatusCode == HttpStatusCode.Conflict).ToArray();
        Assert.Equal(NewsletterSubscription.MAX_SUBSCRIPTIONS_PER_USER, responses.Count(r => r.StatusCode == HttpStatusCode.Created));
        Assert.Equal(REQUEST_COUNT - NewsletterSubscription.MAX_SUBSCRIPTIONS_PER_USER, rejected.Length);
        Assert.Equal(HermesProblemTypeConstants.SUBSCRIPTION_LIMIT_REACHED, await ReadProblemTypeAsync(rejected[0]));
        Assert.Equal(NewsletterSubscription.MAX_SUBSCRIPTIONS_PER_USER, (await LoadSubscriptionsAsync(userId)).Count);
    }

    /// <summary>
    /// Tests that deleting a subscription makes room for a new one, and that the limit of one user does not affect others.
    /// </summary>
    [Fact]
    public async Task Subscription_limit_counts_existing_subscriptions_per_user()
    {
        // Arrange
        using HttpClient client = fixture.Factory.CreateClient();
        (int userId, string email) = await AuthIntegrationFlows.RegisterVerifiedUserAsync(client, fixture);
        await AuthorizeAsync(client, email);
        for (int i = 0; i < NewsletterSubscription.MAX_SUBSCRIPTIONS_PER_USER; i++)
            await PostExpectingAsync(HttpStatusCode.Created);
        await PostExpectingAsync(HttpStatusCode.Conflict);

        // Act
        int newsId = (await LoadSubscriptionsAsync(userId))[0].Id.Value;
        using HttpResponseMessage deleted = await client.DeleteAsync($"{SubscriptionsUrl(userId)}/{newsId}");

        // Assert
        Assert.Equal(HttpStatusCode.NoContent, deleted.StatusCode);
        await PostExpectingAsync(HttpStatusCode.Created);

        using HttpClient otherClient = fixture.Factory.CreateClient();
        (int otherUserId, string otherEmail) = await AuthIntegrationFlows.RegisterVerifiedUserAsync(otherClient, fixture);
        await AuthorizeAsync(otherClient, otherEmail);
        using HttpResponseMessage otherCreated =
            await otherClient.PostAsJsonAsync(SubscriptionsUrl(otherUserId), CreatePayload(isEnabled: true), _jsonWeb);
        Assert.Equal(HttpStatusCode.Created, otherCreated.StatusCode);

        async Task PostExpectingAsync(HttpStatusCode expected)
        {
            using HttpResponseMessage response = await client.PostAsJsonAsync(SubscriptionsUrl(userId), CreatePayload(isEnabled: true), _jsonWeb);
            Assert.Equal(expected, response.StatusCode);
        }
    }

    /// <summary>
    /// Tests that more send times than allowed are rejected when creating and when updating a subscription.
    /// </summary>
    [Fact]
    public async Task Too_many_send_times_return_BadRequest()
    {
        // Arrange
        using HttpClient client = fixture.Factory.CreateClient();
        (int userId, string email) = await AuthIntegrationFlows.RegisterVerifiedUserAsync(client, fixture);
        await AuthorizeAsync(client, email);
        string[] tooManyTimes = Enumerable.Range(0, ScheduleWindow.MAX_SEND_TIMES + 1).Select(minute => $"08:{minute:00}:00").ToArray();
        using HttpResponseMessage valid = await client.PostAsJsonAsync(
            SubscriptionsUrl(userId), CreatePayload(isEnabled: true, times: tooManyTimes[1..]), _jsonWeb);
        Assert.Equal(HttpStatusCode.Created, valid.StatusCode);
        int newsId = Assert.Single(await LoadSubscriptionsAsync(userId)).Id.Value;

        // Act
        using HttpResponseMessage created = await client.PostAsJsonAsync(
            SubscriptionsUrl(userId), CreatePayload(isEnabled: true, times: tooManyTimes), _jsonWeb);
        using HttpResponseMessage updated = await client.PutAsJsonAsync(
            $"{SubscriptionsUrl(userId)}/{newsId}", CreatePayload(isEnabled: true, times: tooManyTimes, id: newsId), _jsonWeb);

        // Assert
        Assert.Equal(HttpStatusCode.BadRequest, created.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, updated.StatusCode);
        Assert.Equal(ScheduleWindow.MAX_SEND_TIMES, Assert.Single(await LoadSubscriptionsAsync(userId)).SendAtTimes.Count);
    }

    /// <summary>
    /// Tests that send times within the same minute are stored once, so a minute never triggers more than one mail.
    /// </summary>
    [Fact]
    public async Task Send_times_are_stored_once_per_minute()
    {
        // Arrange
        using HttpClient client = fixture.Factory.CreateClient();
        (int userId, string email) = await AuthIntegrationFlows.RegisterVerifiedUserAsync(client, fixture);
        await AuthorizeAsync(client, email);

        // Act
        using HttpResponseMessage response = await client.PostAsJsonAsync(
            SubscriptionsUrl(userId), CreatePayload(isEnabled: true, times: ["09:00:50", "09:00:10", "09:01:00"]), _jsonWeb);

        // Assert
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        Assert.Equal([new TimeOnly(9, 0), new TimeOnly(9, 1)], Assert.Single(await LoadSubscriptionsAsync(userId)).SendAtTimes);
    }

    private static string SubscriptionsUrl(int userId) => $"/api/v1/users/{userId}/newsletter-subscriptions";

    private static object CreatePayload(bool isEnabled, string[]? times = null, int id = 0) => new
    {
        id,
        keywords = new[] { "abuse-protection" },
        category = new[] { (int)NewsCategory.Technology },
        languages = new[] { (int)Language.English },
        countries = new[] { (int)Country.Germany },
        sendOnWeekdays = new[] { (int)Weekdays.Monday },
        sendAtTimes = times ?? ["09:00:00"],
        isEnabled,
    };

    private static async Task AuthorizeAsync(HttpClient client, string email)
    {
        string access = await AuthIntegrationFlows.LoginAndGetAccessAsync(client, email, AuthIntegrationFlows.DEFAULT_PASSWORD);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", access);
    }

    private static async Task<string?> ReadProblemTypeAsync(HttpResponseMessage response)
    {
        using JsonDocument problem = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return problem.RootElement.GetProperty("type").GetString();
    }

    private async Task<List<NewsletterSubscription>> LoadSubscriptionsAsync(int userId)
    {
        using IServiceScope scope = fixture.Factory.Services.CreateScope();
        HermesDbContext db = scope.ServiceProvider.GetRequiredService<HermesDbContext>();
        return await db.NewsletterSubscriptions.AsNoTracking()
            .Where(n => n.UserId == new UserId(userId))
            .OrderBy(n => n.Id)
            .ToListAsync();
    }
}

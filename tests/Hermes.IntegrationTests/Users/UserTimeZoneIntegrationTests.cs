using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Hermes.Application.Ports.Outbound.Persistence;
using Hermes.Domain.Entities;
using Hermes.Domain.Enums;
using Hermes.Domain.ValueObjects;
using Hermes.Infrastructure.Adapters.Outbound.Persistence.Data;
using Hermes.IntegrationTests.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Hermes.IntegrationTests.Users;

/// <summary>
/// The time zone of a user with the real API and MySQL: the send times of the newsletters apply in it.
/// </summary>
[Trait("Integration", "Docker")]
[Collection(nameof(HermesIntegrationCollection))]
public sealed class UserTimeZoneIntegrationTests(MySqlApiFixture fixture)
{
    private static readonly TimeZoneInfo Berlin = TimeZoneInfo.FindSystemTimeZoneById("Europe/Berlin");

    /// <summary>
    /// The website sends the time zone of the browser when registering. Without one, the time zone of the server applies,
    /// and the API says which one.
    /// </summary>
    [Theory]
    [InlineData("America/New_York", HttpStatusCode.Created, "America/New_York")]
    [InlineData(null, HttpStatusCode.Created, "Europe/Berlin")]
    [InlineData("W. Europe Standard Time", HttpStatusCode.BadRequest, null)]
    [InlineData("Europe/Atlantis", HttpStatusCode.BadRequest, null)]
    public async Task Registering_Should_StoreTimeZone(string? timeZone, HttpStatusCode status, string? expected)
    {
        // Arrange
        using HttpClient client = fixture.Factory.CreateClient();
        string email = $"tz-{Guid.NewGuid():N}@integration.hermes";

        // Act
        using HttpResponseMessage response = await client.PostAsJsonAsync(
            "/api/v1/users", new { name = "Erika", email, password = AuthIntegrationFlows.DEFAULT_PASSWORD, timeZone });

        // Assert
        Assert.Equal(status, response.StatusCode);
        if (expected is null)
            return;

        JsonElement user = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(expected, user.GetProperty("timeZone").GetString());
        HttpClient signedIn = await SignInAsync(email);
        JsonElement profile = await signedIn.GetFromJsonAsync<JsonElement>($"/api/v1/users/{user.GetProperty("userId").GetInt32()}");
        Assert.Equal(expected, profile.GetProperty("timeZone").GetString());
    }

    /// <summary>
    /// A new time zone plans the newsletters again: Monday, 10:00 is 09:00 UTC in Berlin, but 15:00 UTC in New York. A
    /// newsletter that is already due stays planned, so the worker still sends it.
    /// </summary>
    [Fact]
    public async Task New_time_zone_plans_newsletters_again()
    {
        // Arrange
        using HttpClient anonymous = fixture.Factory.CreateClient();
        (int userId, string email) = await AuthIntegrationFlows.RegisterVerifiedUserAsync(anonymous, fixture);
        HttpClient client = await SignInAsync(email);
        int newsletterId = await CreateNewsletterAsync(client, userId);
        int dueNewsletterId = await CreateNewsletterAsync(client, userId);
        DateTime due = DateTime.UtcNow.AddMinutes(-1);
        await SetNextSlotAsync(dueNewsletterId, due);
        DateTime inBerlin = await GetNextSlotAsync(newsletterId);
        Assert.Equal(DayOfWeek.Monday, TimeZoneInfo.ConvertTimeFromUtc(inBerlin, Berlin).DayOfWeek);
        Assert.Equal(new TimeOnly(10, 0), TimeOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(inBerlin, Berlin)));

        // Act
        using HttpResponseMessage response = await client.PutAsJsonAsync($"/api/v1/users/{userId}/time-zone", new { timeZone = "America/New_York" });

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("America/New_York", (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("timeZone").GetString());
        TimeZoneInfo newYork = TimeZoneInfo.FindSystemTimeZoneById("America/New_York");
        DateTime inNewYork = await GetNextSlotAsync(newsletterId);
        Assert.Equal(DayOfWeek.Monday, TimeZoneInfo.ConvertTimeFromUtc(inNewYork, newYork).DayOfWeek);
        Assert.Equal(new TimeOnly(10, 0), TimeOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(inNewYork, newYork)));
        JsonElement newsletter = await client.GetFromJsonAsync<JsonElement>($"/api/v1/users/{userId}/newsletter-subscriptions/{newsletterId}");
        Assert.Equal(inNewYork, newsletter.GetProperty("nextDeliveryUtc").GetDateTime().ToUniversalTime());
        Assert.Equal(due, await GetNextSlotAsync(dueNewsletterId), TimeSpan.FromSeconds(1));
    }

    [Theory]
    [InlineData("W. Europe Standard Time")]
    [InlineData("Europe/Atlantis")]
    [InlineData("")]
    public async Task Unknown_time_zone_is_rejected(string timeZone)
    {
        using HttpClient anonymous = fixture.Factory.CreateClient();
        (int userId, string email) = await AuthIntegrationFlows.RegisterUserAsync(anonymous);
        HttpClient client = await SignInAsync(email);

        using HttpResponseMessage response = await client.PutAsJsonAsync($"/api/v1/users/{userId}/time-zone", new { timeZone });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Time_zone_of_somebody_else_cannot_be_changed()
    {
        using HttpClient anonymous = fixture.Factory.CreateClient();
        (int otherId, _) = await AuthIntegrationFlows.RegisterUserAsync(anonymous);
        (_, string email) = await AuthIntegrationFlows.RegisterUserAsync(anonymous);
        HttpClient client = await SignInAsync(email);

        using HttpResponseMessage response = await client.PutAsJsonAsync($"/api/v1/users/{otherId}/time-zone", new { timeZone = "America/New_York" });

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    /// <summary>
    /// After each newsletter, the worker plans the next one in the time zone of the owner. It reads it in the same query, so
    /// a change at the same moment cannot leave the old time zone.
    /// </summary>
    [Fact]
    public async Task Worker_plans_next_newsletter_in_time_zone_of_owner()
    {
        // Arrange
        using IServiceScope scope = fixture.Factory.Services.CreateScope();
        (UserId userId, NewsletterSubscription news) = await CreateUserWithNewsletterAsync(scope, "America/New_York");
        INewsletterSchedulerStore scheduler = scope.ServiceProvider.GetRequiredService<INewsletterSchedulerStore>();
        DateTime sentSlot = new(2026, 11, 30, 15, 0, 0, DateTimeKind.Utc);

        // Act: the server is in Berlin
        await scheduler.AdvanceNextDigestSlotAsync(news.Id, userId, Berlin, sentSlot);

        // Assert: Monday, 10:00 in New York
        Assert.Equal(new DateTime(2026, 12, 7, 15, 0, 0, DateTimeKind.Utc), await GetNextSlotAsync(news.Id.Value));
    }

    /// <summary>
    /// Old subscriptions without a planned slot are found by the weekday and time of the server. That would be wrong for
    /// users with their own time zone, so they are left out. Changing the time zone plans all subscriptions of a user.
    /// </summary>
    [Fact]
    public async Task Old_subscriptions_without_slot_only_match_users_without_time_zone()
    {
        // Arrange
        using IServiceScope scope = fixture.Factory.Services.CreateScope();
        (UserId ownUserId, NewsletterSubscription ownZone) = await CreateUserWithNewsletterAsync(scope, "America/New_York");
        (UserId serverUserId, NewsletterSubscription serverZone) = await CreateUserWithNewsletterAsync(scope, timeZoneId: null);
        INewsletterSchedulerStore scheduler = scope.ServiceProvider.GetRequiredService<INewsletterSchedulerStore>();
        DateTime slotStartUtc = new(2026, 11, 30, 9, 0, 0, DateTimeKind.Utc);

        // Act: Monday, 10:00 at the server
        var due = await scheduler.GetDueNewsScheduleForSlotAsync(Weekdays.Monday, 10, 0, slotStartUtc, slotStartUtc.AddMinutes(1));

        // Assert
        Assert.Contains((serverZone.Id, serverUserId, slotStartUtc), due);
        Assert.DoesNotContain(due, item => item.NewsId == ownZone.Id || item.UserId == ownUserId);
    }

    private async Task<HttpClient> SignInAsync(string email)
    {
        HttpClient client = fixture.Factory.CreateClient();
        string token = await AuthIntegrationFlows.LoginAndGetAccessAsync(client, email, AuthIntegrationFlows.DEFAULT_PASSWORD);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return client;
    }

    /// <summary>An active newsletter on Mondays at 10:00.</summary>
    private static async Task<int> CreateNewsletterAsync(HttpClient client, int userId)
    {
        using HttpResponseMessage response = await client.PostAsJsonAsync(
            $"/api/v1/users/{userId}/newsletter-subscriptions",
            new { keywords = new[] { "klima" }, sendOnWeekdays = new[] { "Monday" }, sendAtTimes = new[] { "10:00:00" } });
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("subscriptionId").GetInt32();
    }

    /// <summary>
    /// Creates a verified user and a subscription on Mondays at 10:00 without a planned slot, like old rows. Inserting it
    /// directly leaves the slot empty.
    /// </summary>
    private static async Task<(UserId UserId, NewsletterSubscription News)> CreateUserWithNewsletterAsync(IServiceScope scope, string? timeZoneId)
    {
        IUserRepository users = scope.ServiceProvider.GetRequiredService<IUserRepository>();
        User user = new() { Name = "Erika", Email = $"tz-{Guid.NewGuid():N}@test.local", PasswordHash = "hash", IsEmailVerified = true };
        if (timeZoneId is not null)
            user.ChangeTimeZone(timeZoneId);
        await users.SetUserAsync(user, CancellationToken.None);

        NewsletterSubscription news = NewsletterSubscription.CreateForUser(user.Id);
        news.AssignDigestSchedule(ScheduleWindow.EnsureForDigestScheduling([Weekdays.Monday], [new TimeOnly(10, 0)]));
        Assert.True(await scope.ServiceProvider.GetRequiredService<INewsletterSubscriptionRepository>()
            .TrySetNewsAsync(news, NewsletterSubscription.MAX_SUBSCRIPTIONS_PER_USER));
        return (user.Id, news);
    }

    private async Task<DateTime> GetNextSlotAsync(int newsletterId)
    {
        using IServiceScope scope = fixture.Factory.Services.CreateScope();
        DateTime? slot = await scope.ServiceProvider.GetRequiredService<HermesDbContext>().NewsletterSubscriptions
            .Where(news => news.Id == new NewsletterId(newsletterId))
            .Select(news => news.NextDigestSlotUtc)
            .SingleAsync();
        return DateTime.SpecifyKind(Assert.NotNull(slot), DateTimeKind.Utc);
    }

    private async Task SetNextSlotAsync(int newsletterId, DateTime slotUtc)
    {
        using IServiceScope scope = fixture.Factory.Services.CreateScope();
        await scope.ServiceProvider.GetRequiredService<HermesDbContext>().NewsletterSubscriptions
            .Where(news => news.Id == new NewsletterId(newsletterId))
            .ExecuteUpdateAsync(setters => setters.SetProperty(news => news.NextDigestSlotUtc, slotUtc));
    }
}

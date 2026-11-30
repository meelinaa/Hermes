using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Hermes.Domain.Entities;
using Hermes.Domain.Enums;
using Hermes.Domain.ValueObjects;
using Hermes.Infrastructure.Adapters.Outbound.Persistence.Data;
using Hermes.IntegrationTests.Auth;
using Hermes.IntegrationTests.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using MySqlConnector;

namespace Hermes.IntegrationTests.News;

/// <summary>
/// Tests which parts of a subscription change (M7): PATCH only turns it on or off, and PUT replaces everything else. Neither
/// of them undoes parallel changes (L7).
/// </summary>
[Trait("Integration", "Docker")]
[Collection(nameof(HermesIntegrationCollection))]
public sealed class NewsletterUpdateIntegrationTests(MySqlApiFixture fixture) : IAsyncLifetime
{
    private HttpClient _client = null!;
    private int _userId;
    private string _url = null!;

    public async Task InitializeAsync()
    {
        _client = fixture.Factory.CreateClient();
        (_userId, string email) = await AuthIntegrationFlows.RegisterVerifiedUserAsync(_client, fixture);
        string accessToken = await AuthIntegrationFlows.LoginAndGetAccessAsync(_client, email, AuthIntegrationFlows.DEFAULT_PASSWORD);
        _client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);

        using HttpResponseMessage created = await _client.PostAsJsonAsync(
            $"/api/v1/users/{_userId}/newsletter-subscriptions", CreateSettings());
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        _url = created.Headers.Location!.ToString();
    }

    public Task DisposeAsync()
    {
        _client.Dispose();
        return Task.CompletedTask;
    }

    /// <summary>
    /// Tests that pausing and resuming changes nothing else. After resuming, the next newsletter must be in the future, not
    /// at a time that passed while the subscription was paused.
    /// </summary>
    [Fact]
    public async Task Patch_only_turns_a_subscription_on_or_off()
    {
        // Act & Assert: pause
        using HttpResponseMessage paused = await _client.PatchAsJsonAsync(_url, new { isEnabled = false });
        NewsletterSubscription afterPausing = await LoadAsync();
        Assert.Equal((HttpStatusCode.NoContent, false), (paused.StatusCode, afterPausing.IsEnabled));
        AssertSettingsAreUnchanged(afterPausing);

        // Act & Assert: resume
        await SetNextSlotAsync(DateTime.UtcNow.AddDays(-1));
        using HttpResponseMessage resumed = await _client.PatchAsJsonAsync(_url, new { isEnabled = true });
        NewsletterSubscription afterResuming = await LoadAsync();
        Assert.Equal((HttpStatusCode.NoContent, true), (resumed.StatusCode, afterResuming.IsEnabled));
        AssertSettingsAreUnchanged(afterResuming);
        Assert.True(afterResuming.NextDigestSlotUtc > DateTime.UtcNow);
    }

    /// <summary>
    /// Tests that the state has to be given. Otherwise, a typing mistake would pause the subscription.
    /// </summary>
    [Fact]
    public async Task Patch_without_the_state_returns_BadRequest()
    {
        using HttpResponseMessage response = await _client.PatchAsJsonAsync(_url, new { enabled = false });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.True((await LoadAsync()).IsEnabled);
    }

    /// <summary>
    /// Tests that PUT removes filters that are left out, but does not resume a paused subscription.
    /// </summary>
    [Fact]
    public async Task Put_replaces_everything_except_for_the_state()
    {
        // Arrange
        using HttpResponseMessage paused = await _client.PatchAsJsonAsync(_url, new { isEnabled = false });

        // Act
        using HttpResponseMessage response = await _client.PutAsJsonAsync(_url, new
        {
            id = (await LoadAsync()).Id.Value,
            keywords = new[] { "climate" },
            sendOnWeekdays = new[] { "Friday" },
            sendAtTimes = new[] { "18:30:00" },
        });

        // Assert
        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        NewsletterSubscription subscription = await LoadAsync();
        Assert.Equal(["climate"], subscription.Keywords);
        Assert.Empty(subscription.Category ?? []);
        Assert.Empty(subscription.Languages ?? []);
        Assert.Empty(subscription.Countries ?? []);
        Assert.Equal([Weekdays.Friday], subscription.SendOnWeekdays);
        Assert.Equal([new TimeOnly(18, 30)], subscription.SendAtTimes);
        Assert.False(subscription.IsEnabled);
    }

    /// <summary>
    /// Tests that PUT needs a complete schedule, so a subscription never stays without one.
    /// </summary>
    [Theory]
    [InlineData(null, "08:00:00")]
    [InlineData("Monday", null)]
    public async Task Put_without_a_complete_schedule_returns_BadRequest(string? weekday, string? time)
    {
        // Arrange
        Dictionary<string, object> request = new() { ["id"] = (await LoadAsync()).Id.Value, ["keywords"] = new[] { "climate" } };
        if (weekday is not null)
            request["sendOnWeekdays"] = new[] { weekday };
        if (time is not null)
            request["sendAtTimes"] = new[] { time };

        // Act
        using HttpResponseMessage response = await _client.PutAsJsonAsync(_url, request);

        // Assert
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        AssertSettingsAreUnchanged(await LoadAsync());
    }

    /// <summary>
    /// Tests that saving the form does not undo what happens meanwhile (L7): The user unsubscribes, and the worker plans the
    /// next newsletter. All settings are still replaced, so they never come from two different requests.
    /// </summary>
    [Fact(Timeout = 60_000)]
    public async Task Put_keeps_parallel_changes()
    {
        // Arrange
        NewsletterSubscription before = await LoadAsync();
        DateTime slot = before.NextDigestSlotUtc!.Value.AddDays(7);

        // Act
        using HttpResponseMessage response = await SendDuringChangeAsync(
            """UPDATE news SET IsEnabled = 0, NextDigestSlotUtc = @slot, Keywords = '["parallel"]' WHERE UserId = @userId""",
            () => _client.PutAsJsonAsync(_url, CreateSettings(before.Id.Value)),
            slot);

        // Assert
        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        NewsletterSubscription after = await LoadAsync();
        Assert.Equal<(bool, DateTime?)>((false, slot), (after.IsEnabled, after.NextDigestSlotUtc));
        AssertSettingsAreUnchanged(after);
    }

    /// <summary>
    /// Tests that turning a subscription off does not undo parallel changes of its settings (L7).
    /// </summary>
    [Fact(Timeout = 60_000)]
    public async Task Patch_keeps_parallel_changes()
    {
        // Act
        using HttpResponseMessage response = await SendDuringChangeAsync(
            """UPDATE news SET Keywords = '["parallel"]', SendAtTimes = '["09:30:00"]' WHERE UserId = @userId""",
            () => _client.PatchAsJsonAsync(_url, new { isEnabled = false }));

        // Assert
        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        NewsletterSubscription after = await LoadAsync();
        Assert.False(after.IsEnabled);
        Assert.Equal(["parallel"], after.Keywords);
        Assert.Equal([new TimeOnly(9, 30)], after.SendAtTimes);
    }

    /// <summary>
    /// Tests that a subscription is not found if it is deleted meanwhile (L7). This used to be an unexpected error (500).
    /// </summary>
    [Theory(Timeout = 60_000)]
    [InlineData("PUT")]
    [InlineData("PATCH")]
    [InlineData("DELETE")]
    public async Task Requests_return_NotFound_if_the_subscription_is_deleted_meanwhile(string method)
    {
        // Arrange
        using HttpRequestMessage request = new(new HttpMethod(method), _url);
        if (method == "PUT")
            request.Content = JsonContent.Create(CreateSettings((await LoadAsync()).Id.Value));
        else if (method == "PATCH")
            request.Content = JsonContent.Create(new { isEnabled = false });

        // Act
        using HttpResponseMessage response = await SendDuringChangeAsync(
            "DELETE FROM news WHERE UserId = @userId", () => _client.SendAsync(request));

        // Assert
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    /// <summary>
    /// Tests that an overdue newsletter is still sent if the user changes anything except for its schedule (L7). It used to be
    /// skipped, because the next one was planned instead.
    /// </summary>
    [Fact]
    public async Task Overdue_newsletter_stays_planned_if_its_schedule_does_not_change()
    {
        // Arrange
        DateTime slot = DateTime.UtcNow.Date.AddDays(-1);
        await SetNextSlotAsync(slot);
        Dictionary<string, object> settings = CreateSettings((await LoadAsync()).Id.Value);
        settings["keywords"] = new[] { "climate" };

        // Act
        using HttpResponseMessage saved = await _client.PutAsJsonAsync(_url, settings);
        DateTime? slotAfterSaving = (await LoadAsync()).NextDigestSlotUtc;
        using HttpResponseMessage turnedOn = await _client.PatchAsJsonAsync(_url, new { isEnabled = true });

        // Assert
        Assert.Equal((HttpStatusCode.NoContent, HttpStatusCode.NoContent), (saved.StatusCode, turnedOn.StatusCode));
        NewsletterSubscription after = await LoadAsync();
        Assert.Equal(["climate"], after.Keywords);
        Assert.Equal<(DateTime?, DateTime?)>((slot, slot), (slotAfterSaving, after.NextDigestSlotUtc));
    }

    /// <summary>
    /// Tests that nothing is saved if the subscription may not be active, here because the email address is not verified.
    /// </summary>
    [Fact]
    public async Task Rejected_change_is_not_saved()
    {
        // Arrange
        using (IServiceScope scope = fixture.Factory.Services.CreateScope())
        {
            await scope.ServiceProvider.GetRequiredService<HermesDbContext>().Users
                .Where(user => user.Id == new UserId(_userId))
                .ExecuteUpdateAsync(setters => setters.SetProperty(user => user.IsEmailVerified, false));
        }

        Dictionary<string, object> settings = CreateSettings((await LoadAsync()).Id.Value);
        settings["keywords"] = new[] { "climate" };

        // Act
        using HttpResponseMessage response = await _client.PutAsJsonAsync(_url, settings);

        // Assert
        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        AssertSettingsAreUnchanged(await LoadAsync());
    }

    /// <summary>
    /// The settings of the subscription that all tests start with. Requests that replace them also need its ID.
    /// </summary>
    private static Dictionary<string, object> CreateSettings(int? id = null)
    {
        Dictionary<string, object> settings = new()
        {
            ["keywords"] = new[] { "markets" },
            ["category"] = new[] { "Business" },
            ["languages"] = new[] { "English" },
            ["countries"] = new[] { "Austria" },
            ["sendOnWeekdays"] = new[] { "Monday" },
            ["sendAtTimes"] = new[] { "08:00:00" },
        };
        if (id is { } value)
            settings["id"] = value;
        return settings;
    }

    /// <summary>
    /// Sends a request while somebody else changes the subscription. This change is only completed after the request has
    /// started to wait for it. Until then, the request can only see the old data.
    /// </summary>
    private async Task<HttpResponseMessage> SendDuringChangeAsync(
        string changeSql, Func<Task<HttpResponseMessage>> sendAsync, DateTime? slot = null)
    {
        // Arrange: only root can see what waits for a lock. Its password is the same.
        MySqlConnectionStringBuilder builder = new(fixture.ConnectionString) { UserID = "root" };
        await using MySqlConnection connection = new(builder.ConnectionString);
        await connection.OpenAsync();
        await using MySqlTransaction transaction = await connection.BeginTransactionAsync();
        await using MySqlCommand change = new(changeSql, connection, transaction);
        change.Parameters.AddWithValue("@userId", _userId);
        change.Parameters.AddWithValue("@slot", slot);
        Assert.Equal(1, await change.ExecuteNonQueryAsync());

        // Act
        Task<HttpResponseMessage> request = sendAsync();
        await using MySqlCommand countWaiting = new("SELECT COUNT(*) FROM performance_schema.data_lock_waits", connection, transaction);
        while (Convert.ToInt64(await countWaiting.ExecuteScalarAsync()) == 0)
        {
            Assert.False(request.IsCompleted, "The request did not wait for the other change.");
            await Task.Delay(50);
        }

        await transaction.CommitAsync();
        return await request;
    }

    private static void AssertSettingsAreUnchanged(NewsletterSubscription subscription)
    {
        Assert.Equal(["markets"], subscription.Keywords);
        Assert.Equal([NewsCategory.Business], subscription.Category);
        Assert.Equal([Language.English], subscription.Languages);
        Assert.Equal([Country.Austria], subscription.Countries);
        Assert.Equal([Weekdays.Monday], subscription.SendOnWeekdays);
        Assert.Equal([new TimeOnly(8, 0)], subscription.SendAtTimes);
    }

    private async Task<NewsletterSubscription> LoadAsync()
    {
        using IServiceScope scope = fixture.Factory.Services.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<HermesDbContext>().NewsletterSubscriptions.AsNoTracking()
            .SingleAsync(subscription => subscription.UserId == new UserId(_userId));
    }

    private async Task SetNextSlotAsync(DateTime slot)
    {
        using IServiceScope scope = fixture.Factory.Services.CreateScope();
        await scope.ServiceProvider.GetRequiredService<HermesDbContext>().NewsletterSubscriptions
            .Where(subscription => subscription.UserId == new UserId(_userId))
            .ExecuteUpdateAsync(setters => setters.SetProperty(subscription => subscription.NextDigestSlotUtc, slot));
    }
}

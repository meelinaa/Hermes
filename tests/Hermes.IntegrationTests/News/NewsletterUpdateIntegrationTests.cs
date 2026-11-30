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

namespace Hermes.IntegrationTests.News;

/// <summary>
/// Tests which parts of a subscription change (M7): PATCH only turns it on or off, and PUT replaces everything else.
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

        using HttpResponseMessage created = await _client.PostAsJsonAsync($"/api/v1/users/{_userId}/newsletter-subscriptions", new
        {
            keywords = new[] { "markets" },
            category = new[] { "Business" },
            languages = new[] { "English" },
            countries = new[] { "Austria" },
            sendOnWeekdays = new[] { "Monday" },
            sendAtTimes = new[] { "08:00:00" },
        });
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

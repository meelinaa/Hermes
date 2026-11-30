using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Hermes.Application.Ports.Outbound.Persistence;
using Hermes.Domain.ValueObjects;
using Hermes.Infrastructure.Adapters.Outbound.Persistence.Data;
using Hermes.IntegrationTests.Auth;
using Hermes.IntegrationTests.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Hermes.IntegrationTests.News;

/// <summary>
/// Tests on MySQL how the next date of a newsletter is planned after a delivery.
/// </summary>
[Trait("Integration", "Docker")]
[Collection(nameof(HermesIntegrationCollection))]
public sealed class NewsletterNextSlotIntegrationTests(MySqlApiFixture fixture)
{
    private static readonly DateTime _monday = new(2026, 12, 7, 9, 0, 0, DateTimeKind.Utc);

    /// <summary>
    /// Tests that the next date is planned exactly once, even if a job is repeated. It must not replace a later date, e.g.
    /// after the schedule has changed, and it must not change newsletters of other users.
    /// </summary>
    [Theory]
    [InlineData(null, true, 7 * 24 * 60)]
    [InlineData(0, true, 7 * 24 * 60)]
    [InlineData(1, true, 1)]
    [InlineData(0, false, 0)]
    public async Task Next_date_is_planned_once(int? plannedMinutes, bool isOwner, int expectedMinutes)
    {
        // Arrange
        using HttpClient client = fixture.Factory.CreateClient();
        (int userId, string email) = await AuthIntegrationFlows.RegisterUserAsync(client);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(
            "Bearer", await AuthIntegrationFlows.LoginAndGetAccessAsync(client, email, AuthIntegrationFlows.DEFAULT_PASSWORD));
        using HttpResponseMessage response = await client.PostAsJsonAsync(
            $"/api/v1/users/{userId}/newsletter-subscriptions",
            new { sendOnWeekdays = new[] { "Monday" }, sendAtTimes = new[] { "09:00:00" }, isEnabled = false });
        response.EnsureSuccessStatusCode();
        using JsonDocument json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        NewsletterId id = new(json.RootElement.GetProperty("subscriptionId").GetInt32());
        DateTime? planned = plannedMinutes is { } minutes ? _monday.AddMinutes(minutes) : null;
        await UseDatabaseAsync(db => db.NewsletterSubscriptions.Where(news => news.Id == id)
            .ExecuteUpdateAsync(setters => setters.SetProperty(news => news.NextDigestSlotUtc, planned)));

        for (int attempt = 0; attempt < 2; attempt++)
        {
            // Act
            using IServiceScope scope = fixture.Factory.Services.CreateScope();
            await scope.ServiceProvider.GetRequiredService<INewsletterSubscriptionRepository>()
                .AdvanceNextDigestSlotAsync(id, new UserId(isOwner ? userId : userId + 1), TimeZoneInfo.Utc, _monday);

            // Assert
            DateTime? next = await UseDatabaseAsync(db => db.NewsletterSubscriptions.AsNoTracking()
                .Where(news => news.Id == id)
                .Select(news => news.NextDigestSlotUtc)
                .SingleAsync());
            Assert.Equal(_monday.AddMinutes(expectedMinutes), next);
        }
    }

    private async Task<T> UseDatabaseAsync<T>(Func<HermesDbContext, Task<T>> action)
    {
        using IServiceScope scope = fixture.Factory.Services.CreateScope();
        return await action(scope.ServiceProvider.GetRequiredService<HermesDbContext>());
    }
}

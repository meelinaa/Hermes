using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Hermes.Application.Ports.Outbound.Persistence;
using Hermes.Domain.Entities;
using Hermes.Domain.Enums;
using Hermes.Domain.ValueObjects;
using Hermes.Infrastructure.Adapters.Outbound.Persistence.Data;
using Hermes.IntegrationTests.Auth;
using Hermes.IntegrationTests.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using MySqlConnector;
using Xunit;

namespace Hermes.IntegrationTests.Persistence;

/// <summary>
/// Verifies the migrated MySQL schema and the digest slot reservation against a real database.
/// The InMemory provider used by unit tests enforces neither nullability nor unique indexes, so these
/// checks must run on MySQL.
/// </summary>
[Trait("Integration", "Docker")]
[Collection(nameof(HermesIntegrationCollection))]
public sealed class NotificationLogSlotReservationIntegrationTests(MySqlApiFixture fixture)
{
    private const string SLOT_INDEX = "UX_notification_logs_slot_reservation";
    private static readonly JsonSerializerOptions _jsonWeb = new(JsonSerializerDefaults.Web);
    private static readonly TimeSpan _lease = TimeSpan.FromSeconds(60);

    /// <summary>
    /// Tests that the EF model matches the latest migration snapshot, so <c>database update</c> creates exactly the modelled schema.
    /// </summary>
    [Fact]
    public async Task Migrations_Should_HaveNoPendingModelChanges()
    {
        // Arrange
        await using HermesDbContext db = CreateDbContext();

        // Act
        bool hasPendingChanges = db.Database.HasPendingModelChanges();

        // Assert
        Assert.False(hasPendingChanges, "The EF model differs from the migration snapshot. Add a migration.");
    }

    /// <summary>
    /// Tests that the migrated schema contains the unique slot reservation index on the expected columns.
    /// </summary>
    [Fact]
    public async Task Schema_Should_ContainUniqueSlotReservationIndex()
    {
        // Arrange
        await using MySqlConnection connection = new(fixture.ConnectionString);
        await connection.OpenAsync();
        await using MySqlCommand command = connection.CreateCommand();
        command.CommandText =
            """
            SELECT MIN(NON_UNIQUE), GROUP_CONCAT(COLUMN_NAME ORDER BY SEQ_IN_INDEX)
            FROM information_schema.STATISTICS
            WHERE TABLE_SCHEMA = DATABASE() AND TABLE_NAME = 'notification_logs' AND INDEX_NAME = @index
            """;
        command.Parameters.AddWithValue("@index", SLOT_INDEX);

        // Act
        await using MySqlDataReader reader = await command.ExecuteReaderAsync();
        Assert.True(await reader.ReadAsync());

        // Assert
        Assert.False(reader.IsDBNull(0), $"Index {SLOT_INDEX} does not exist.");
        Assert.Equal(0L, Convert.ToInt64(reader.GetValue(0)));
        Assert.Equal("UserId,NewsId,Channel,ScheduledSlotUtc", reader.GetString(1));
    }

    /// <summary>
    /// Tests that a pending reservation (no send time yet) can be persisted, i.e. <c>SentAt</c> is nullable in the database.
    /// </summary>
    [Fact]
    public async Task TryReserveSlotAsync_Should_PersistPendingRow_When_SentAtIsNull()
    {
        // Arrange
        (UserId userId, NewsletterId newsId) = await CreateUserWithSubscriptionAsync();
        DateTime slotUtc = new(2026, 12, 1, 8, 0, 0, DateTimeKind.Utc);
        NotificationLog log = NotificationLog.Create(userId, DeliveryChannel.Email, slotUtc, newsId);

        using IServiceScope scope = fixture.Factory.Services.CreateScope();
        INotificationLogRepository repository = scope.ServiceProvider.GetRequiredService<INotificationLogRepository>();

        // Act
        SlotReservationResult result = await repository.TryReserveSlotAsync(log, _lease);

        // Assert
        Assert.Equal(SlotReservationStatus.Reserved, result.Status);
        await using HermesDbContext db = CreateDbContext();
        NotificationLog stored = await db.NotificationLogs.AsNoTracking().SingleAsync(n => n.Id == result.Log!.Id);
        Assert.Equal(NotificationStatus.Pending, stored.Status);
        Assert.Null(stored.SentAt);
    }

    /// <summary>
    /// Tests that a second worker reserving the same slot hits the unique index and is told the slot is leased,
    /// instead of failing with an unrelated <c>EmailAlreadyExistsException</c>. Only one row may exist afterwards.
    /// </summary>
    [Fact]
    public async Task TryReserveSlotAsync_Should_ReturnActiveLease_When_SlotAlreadyReservedOnMySql()
    {
        // Arrange
        (UserId userId, NewsletterId newsId) = await CreateUserWithSubscriptionAsync();
        DateTime slotUtc = new(2026, 12, 2, 8, 0, 0, DateTimeKind.Utc);

        // Act – two independent scopes simulate two workers
        SlotReservationResult first = await ReserveInNewScopeAsync(NotificationLog.Create(userId, DeliveryChannel.Email, slotUtc, newsId));
        SlotReservationResult second = await ReserveInNewScopeAsync(NotificationLog.Create(userId, DeliveryChannel.Email, slotUtc, newsId));

        // Assert
        Assert.Equal(SlotReservationStatus.Reserved, first.Status);
        Assert.Equal(SlotReservationStatus.ActiveLeaseInProgress, second.Status);
        await using HermesDbContext db = CreateDbContext();
        int rows = await db.NotificationLogs.CountAsync(n => n.UserId == userId && n.NewsId == newsId && n.ScheduledSlotUtc == slotUtc);
        Assert.Equal(1, rows);
    }

    /// <summary>
    /// Tests that a Hangfire retry after a failed delivery reopens the existing log on MySQL (H3) instead of
    /// treating the slot as already sent, and that the retry is refused once all attempts are used up.
    /// </summary>
    [Fact]
    public async Task TryReserveSlotAsync_Should_ReopenFailedDelivery_UntilRetryLimitOnMySql()
    {
        // Arrange
        (UserId userId, NewsletterId newsId) = await CreateUserWithSubscriptionAsync();
        DateTime slotUtc = new(2026, 12, 3, 8, 0, 0, DateTimeKind.Utc);
        SlotReservationResult first = await ReserveInNewScopeAsync(NotificationLog.Create(userId, DeliveryChannel.Email, slotUtc, newsId));
        int logId = first.Log!.Id;

        // Act + Assert: each failed attempt can be retried until the limit is reached
        for (int attempt = 1; attempt <= NotificationLog.MAX_DELIVERY_ATTEMPTS; attempt++)
        {
            await MarkFailedAsync(logId);
            SlotReservationResult retry = await ReserveInNewScopeAsync(NotificationLog.Create(userId, DeliveryChannel.Email, slotUtc, newsId));

            if (attempt < NotificationLog.MAX_DELIVERY_ATTEMPTS)
            {
                Assert.Equal(SlotReservationStatus.Reclaimed, retry.Status);
                Assert.Equal(logId, retry.Log!.Id);
            }
            else
            {
                Assert.Equal(SlotReservationStatus.RetryLimitReached, retry.Status);
            }
        }

        await using HermesDbContext db = CreateDbContext();
        NotificationLog stored = await db.NotificationLogs.AsNoTracking().SingleAsync(n => n.Id == logId);
        Assert.Equal(NotificationStatus.Failed, stored.Status);
        Assert.Equal(NotificationLog.MAX_DELIVERY_ATTEMPTS, stored.RetryCount);
    }

    /// <summary>
    /// Tests that exactly one worker gets a slot when eight try at the same moment, for each way to get one: the slot is
    /// new, its delivery stopped halfway, or its delivery failed.
    /// </summary>
    [Theory]
    [InlineData("new", SlotReservationStatus.Reserved)]
    [InlineData("stopped", SlotReservationStatus.Reclaimed)]
    [InlineData("failed", SlotReservationStatus.Reclaimed)]
    public async Task TryReserveSlotAsync_Should_GrantExactlyOneReservation_When_WorkersRaceSameSlot(
        string delivery, SlotReservationStatus expectedStatus)
    {
        // Arrange
        (UserId userId, NewsletterId newsId) = await CreateUserWithSubscriptionAsync();

        for (int round = 0; round < 10; round++)
        {
            DateTime slotUtc = new DateTime(2026, 12, 4, 8, 0, 0, DateTimeKind.Utc).AddMinutes(round);
            if (delivery != "new")
            {
                SlotReservationResult previous = await ReserveInNewScopeAsync(NotificationLog.Create(userId, DeliveryChannel.Email, slotUtc, newsId));
                if (delivery == "failed")
                    await MarkFailedAsync(previous.Log!.Id);
                else
                    await ExpireLeaseAsync(previous.Log!.Id);
            }

            // Act
            TaskCompletionSource start = new(TaskCreationOptions.RunContinuationsAsynchronously);
            Task<SlotReservationResult>[] workers = [.. Enumerable.Range(0, 8).Select(async _ =>
            {
                await start.Task;
                return await ReserveInNewScopeAsync(NotificationLog.Create(userId, DeliveryChannel.Email, slotUtc, newsId));
            })];
            start.SetResult();
            SlotReservationResult[] results = await Task.WhenAll(workers);

            // Assert
            Assert.Equal(expectedStatus, Assert.Single(results, result => result.IsAcquired).Status);
            Assert.All(
                results.Where(result => !result.IsAcquired),
                result => Assert.Equal(SlotReservationStatus.ActiveLeaseInProgress, result.Status));
            await using HermesDbContext db = CreateDbContext();
            Assert.Equal(1, await db.NotificationLogs.CountAsync(n => n.NewsId == newsId && n.ScheduledSlotUtc == slotUtc));
        }
    }

    /// <summary>
    /// Moves the start of a delivery back, as if its worker had stopped without finishing it.
    /// </summary>
    /// <summary>
    /// Tests that a skipped newsletter is final (M8), even after the lease has expired: another job for the same slot does
    /// not try it again, and the cleanup of stopped deliveries does not mark it as failed.
    /// </summary>
    [Fact]
    public async Task SkippedSlot_Should_BeFinalOnMySql()
    {
        // Arrange
        (UserId userId, NewsletterId newsId) = await CreateUserWithSubscriptionAsync();
        DateTime slotUtc = new(2026, 12, 5, 8, 0, 0, DateTimeKind.Utc);
        NotificationLog CreateLog() => NotificationLog.Create(userId, DeliveryChannel.Email, slotUtc, newsId);
        using IServiceScope scope = fixture.Factory.Services.CreateScope();
        INotificationLogRepository repository = scope.ServiceProvider.GetRequiredService<INotificationLogRepository>();
        NotificationLog log = (await repository.TryReserveSlotAsync(CreateLog(), _lease)).Log!;
        log.MarkAsSkipped();
        await repository.UpdateNotificationLogAsync(log);
        await ExpireLeaseAsync(log.Id);

        // Act
        SlotReservationResult result = await ReserveInNewScopeAsync(CreateLog());
        await repository.ReapStalePendingNotificationsAsync(_lease);

        // Assert
        Assert.Equal((SlotReservationStatus.AlreadySkipped, false), (result.Status, result.IsAcquired));
        await using HermesDbContext db = CreateDbContext();
        NotificationLog stored = await db.NotificationLogs.AsNoTracking().SingleAsync(n => n.UserId == userId);
        Assert.Equal((NotificationStatus.Skipped, null, 0), (stored.Status, stored.ErrorMessage, stored.RetryCount));
    }

    private async Task ExpireLeaseAsync(int logId)
    {
        DateTime startedAtUtc = DateTime.UtcNow - (2 * _lease);
        await using HermesDbContext db = CreateDbContext();
        await db.NotificationLogs.Where(n => n.Id == logId)
            .ExecuteUpdateAsync(setters => setters.SetProperty(n => n.CreatedAtUtc, startedAtUtc));
    }

    private async Task MarkFailedAsync(int logId)
    {
        using IServiceScope scope = fixture.Factory.Services.CreateScope();
        INotificationLogRepository repository = scope.ServiceProvider.GetRequiredService<INotificationLogRepository>();
        await using HermesDbContext db = CreateDbContext();
        NotificationLog log = await db.NotificationLogs.SingleAsync(n => n.Id == logId);
        log.MarkAsFailed("SMTP timeout");
        await repository.UpdateNotificationLogAsync(log);
    }

    private async Task<SlotReservationResult> ReserveInNewScopeAsync(NotificationLog log)
    {
        using IServiceScope scope = fixture.Factory.Services.CreateScope();
        INotificationLogRepository repository = scope.ServiceProvider.GetRequiredService<INotificationLogRepository>();
        return await repository.TryReserveSlotAsync(log, _lease);
    }

    private HermesDbContext CreateDbContext() =>
        new(new DbContextOptionsBuilder<HermesDbContext>()
            .UseMySql(fixture.ConnectionString, HermesMySqlServerVersionConstants.PinnedMysql84)
            .Options);

    private async Task<(UserId UserId, NewsletterId NewsId)> CreateUserWithSubscriptionAsync()
    {
        using HttpClient client = fixture.Factory.CreateClient();
        (int userId, string email) = await AuthIntegrationFlows.RegisterVerifiedUserAsync(client, fixture);
        string access = await AuthIntegrationFlows.LoginAndGetAccessAsync(client, email, AuthIntegrationFlows.DEFAULT_PASSWORD);

        using HttpRequestMessage request = new(HttpMethod.Post, $"/api/v1/users/{userId}/newsletter-subscriptions");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", access);
        request.Content = JsonContent.Create(
            new
            {
                keywords = new[] { "slot-reservation" },
                category = new[] { (int)NewsCategory.Technology },
                languages = new[] { (int)Language.English },
                countries = new[] { (int)Country.Germany },
                sendOnWeekdays = new[] { (int)Weekdays.Monday },
                sendAtTimes = new[] { "09:00:00" },
            },
            options: _jsonWeb);

        using HttpResponseMessage response = await client.SendAsync(request);
        response.EnsureSuccessStatusCode();
        using JsonDocument json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return (new UserId(userId), new NewsletterId(json.RootElement.GetProperty("subscriptionId").GetInt32()));
    }
}

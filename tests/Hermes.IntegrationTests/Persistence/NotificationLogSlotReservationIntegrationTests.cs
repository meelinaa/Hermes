using System.Data.Common;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Hermes.Application.Ports.Outbound.Persistence;
using Hermes.Domain.Entities;
using Hermes.Domain.Enums;
using Hermes.Domain.ValueObjects;
using Hermes.Infrastructure.Adapters.Outbound.Persistence.Data;
using Hermes.Infrastructure.Adapters.Outbound.Persistence.Repositories;
using Hermes.IntegrationTests.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;
using MySqlConnector;

namespace Hermes.IntegrationTests.Persistence;

/// <summary>
/// Verifies the migrated MySQL schema, the digest slot reservation, and the cleanup of stopped deliveries on MySQL.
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
        NotificationLog log = NotificationLog.Create(userId, DeliveryChannel.Email, slotUtc, newsId, DateTime.UtcNow);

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
        SlotReservationResult first = await ReserveInNewScopeAsync(NotificationLog.Create(userId, DeliveryChannel.Email, slotUtc, newsId, DateTime.UtcNow));
        SlotReservationResult second = await ReserveInNewScopeAsync(NotificationLog.Create(userId, DeliveryChannel.Email, slotUtc, newsId, DateTime.UtcNow));

        // Assert
        Assert.Equal(SlotReservationStatus.Reserved, first.Status);
        Assert.Equal(SlotReservationStatus.ActiveLeaseInProgress, second.Status);
        await using HermesDbContext db = CreateDbContext();
        int rows = await db.NotificationLogs.CountAsync(n => n.UserId == userId && n.NewsId == newsId && n.ScheduledSlotUtc == slotUtc);
        Assert.Equal(1, rows);
    }

    /// <summary>
    /// Tests that a Hangfire retry after a failed delivery reopens the existing log on MySQL (H3) instead of
    /// treating the slot as already sent, and that the retry is refused once all attempts are used up. This also applies
    /// to stopped deliveries (L43). Otherwise, a newsletter that makes the worker crash could do so again and again.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TryReserveSlotAsync_Should_ReopenFailedDelivery_UntilRetryLimitOnMySql(bool hasStopped)
    {
        // Arrange
        (UserId userId, NewsletterId newsId) = await CreateUserWithSubscriptionAsync();
        DateTime slotUtc = new(2026, 12, 3, 8, 0, 0, DateTimeKind.Utc);
        SlotReservationResult first = await ReserveInNewScopeAsync(NotificationLog.Create(userId, DeliveryChannel.Email, slotUtc, newsId, DateTime.UtcNow));
        int logId = first.Log!.Id;

        // Act + Assert: each failed attempt can be retried until the limit is reached
        for (int attempt = 1; attempt <= NotificationLog.MAX_DELIVERY_ATTEMPTS; attempt++)
        {
            await (hasStopped ? ExpireLeaseAsync(logId) : MarkFailedAsync(logId));
            SlotReservationResult retry = await ReserveInNewScopeAsync(NotificationLog.Create(userId, DeliveryChannel.Email, slotUtc, newsId, DateTime.UtcNow));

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
                SlotReservationResult previous = await ReserveInNewScopeAsync(NotificationLog.Create(userId, DeliveryChannel.Email, slotUtc, newsId, DateTime.UtcNow));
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
                return await ReserveInNewScopeAsync(NotificationLog.Create(userId, DeliveryChannel.Email, slotUtc, newsId, DateTime.UtcNow));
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
    /// Tests that a sent or skipped (M8) newsletter is final, even after the lease has expired: another job for the same slot
    /// does not try it again, and the cleanup of stopped deliveries does not mark it as failed.
    /// </summary>
    [Theory]
    [InlineData(NotificationStatus.Sent, SlotReservationStatus.AlreadySent)]
    [InlineData(NotificationStatus.Skipped, SlotReservationStatus.AlreadySkipped)]
    public async Task FinishedSlot_Should_BeFinalOnMySql(NotificationStatus status, SlotReservationStatus expected)
    {
        // Arrange
        (UserId userId, NewsletterId newsId) = await CreateUserWithSubscriptionAsync();
        DateTime slotUtc = new(2026, 12, 5, 8, 0, 0, DateTimeKind.Utc);
        NotificationLog CreateLog() => NotificationLog.Create(userId, DeliveryChannel.Email, slotUtc, newsId, DateTime.UtcNow);
        using IServiceScope scope = fixture.Factory.Services.CreateScope();
        INotificationLogRepository repository = scope.ServiceProvider.GetRequiredService<INotificationLogRepository>();
        NotificationLog log = (await repository.TryReserveSlotAsync(CreateLog(), _lease)).Log!;
        if (status == NotificationStatus.Sent)
            log.MarkAsSent(slotUtc);
        else
            log.MarkAsSkipped();
        await repository.UpdateNotificationLogAsync(log);
        await ExpireLeaseAsync(log.Id);

        // Act
        SlotReservationResult result = await ReserveInNewScopeAsync(CreateLog());
        await repository.ReapStalePendingNotificationsAsync(_lease);

        // Assert
        Assert.Equal((expected, false), (result.Status, result.IsAcquired));
        await using HermesDbContext db = CreateDbContext();
        NotificationLog stored = await db.NotificationLogs.AsNoTracking().SingleAsync(n => n.UserId == userId);
        Assert.Equal((status, null, 0), (stored.Status, stored.ErrorMessage, stored.RetryCount));
    }

    /// <summary>
    /// Tests that another worker takes over a delivery exactly when its lease ends.
    /// </summary>
    [Theory]
    [InlineData(1, SlotReservationStatus.ActiveLeaseInProgress)]
    [InlineData(0, SlotReservationStatus.Reclaimed)]
    public async Task TryReserveSlotAsync_Should_TakeOverDelivery_When_LeaseEnds(int secondsLeft, SlotReservationStatus expected)
    {
        // Arrange
        (UserId userId, NewsletterId newsId) = await CreateUserWithSubscriptionAsync();
        DateTime now = new(2026, 12, 6, 8, 5, 0, DateTimeKind.Utc);
        DateTime slotUtc = now.AddMinutes(-5);
        await SaveAsync(NotificationLog.Create(userId, DeliveryChannel.Email, slotUtc, newsId, now - _lease + TimeSpan.FromSeconds(secondsLeft)));

        // Act
        await using HermesDbContext db = CreateDbContext();
        SlotReservationResult result = await new NotificationLogRepository(db, new FakeTimeProvider(now))
            .TryReserveSlotAsync(NotificationLog.Create(userId, DeliveryChannel.Email, slotUtc, newsId, now), _lease);

        // Assert
        Assert.Equal(expected, result.Status);
        await using HermesDbContext check = CreateDbContext();
        NotificationLog stored = await check.NotificationLogs.AsNoTracking().SingleAsync(log => log.UserId == userId);
        Assert.Equal(
            expected == SlotReservationStatus.Reclaimed ? (now, 1) : (now - _lease + TimeSpan.FromSeconds(secondsLeft), 0),
            (stored.CreatedAtUtc, stored.RetryCount));
    }

    /// <summary>
    /// Tests that exactly one job takes over a stopped delivery if something else changes it right before this job (L43). If
    /// the reaper marks it as failed, this job must still take it over, because after a crash, nothing else sends the
    /// newsletter. If another worker takes it over, this job must not send the newsletter too.
    /// </summary>
    [Theory]
    [InlineData("reaper", SlotReservationStatus.Reclaimed)]
    [InlineData("worker", SlotReservationStatus.ActiveLeaseInProgress)]
    public async Task TryReserveSlotAsync_Should_TakeOverDeliveryOnce_When_SomethingElseIsFaster(
        string other, SlotReservationStatus expected)
    {
        // Arrange
        (UserId userId, NewsletterId newsId) = await CreateUserWithSubscriptionAsync();
        DateTime now = new(2026, 12, 7, 8, 5, 0, DateTimeKind.Utc);
        DateTime slotUtc = now.AddMinutes(-5);
        NotificationLog stopped = NotificationLog.Create(userId, DeliveryChannel.Email, slotUtc, newsId, now - _lease);
        await SaveAsync(stopped);
        FirstUpdateInterceptor change = new(async () =>
        {
            if (other == "reaper")
                await MarkFailedAsync(stopped.Id);
            else
                Assert.True((await ReserveAsync()).IsAcquired);
        });

        // Act
        SlotReservationResult result = await ReserveAsync(change);

        // Assert
        Assert.True(change.HasRun);
        Assert.Equal((expected, expected == SlotReservationStatus.Reclaimed), (result.Status, result.IsAcquired));
        await using HermesDbContext check = CreateDbContext();
        NotificationLog stored = await check.NotificationLogs.AsNoTracking().SingleAsync(entry => entry.UserId == userId);
        Assert.Equal((NotificationStatus.Pending, now, 1), (stored.Status, stored.CreatedAtUtc, stored.RetryCount));
        if (result.Log is { } log)
            Assert.Equal((stored.Id, stored.Status, stored.CreatedAtUtc, stored.RetryCount), (log.Id, log.Status, log.CreatedAtUtc, log.RetryCount));

        async Task<SlotReservationResult> ReserveAsync(params IInterceptor[] interceptors)
        {
            await using HermesDbContext db = CreateDbContext(interceptors);
            return await new NotificationLogRepository(db, new FakeTimeProvider(now))
                .TryReserveSlotAsync(NotificationLog.Create(userId, DeliveryChannel.Email, slotUtc, newsId, now), _lease);
        }
    }

    /// <summary>
    /// Tests that only stopped deliveries are marked as failed, and that their attempts count (L9). The clock is in the past,
    /// so this does not affect the data of other tests.
    /// </summary>
    [Fact]
    public async Task ReapStalePendingNotificationsAsync_Should_OnlyFailStoppedDeliveries()
    {
        // Arrange
        (UserId userId, NewsletterId newsId) = await CreateUserWithSubscriptionAsync();
        DateTime now = new(2020, 1, 1, 12, 0, 0, DateTimeKind.Utc);
        TimeSpan limit = TimeSpan.FromMinutes(5);
        NotificationLog stopped = NotificationLog.Create(userId, DeliveryChannel.Email, now.AddMinutes(-3), newsId, now - limit);
        NotificationLog running = NotificationLog.Create(
            userId, DeliveryChannel.Email, now.AddMinutes(-2), newsId, now - limit + TimeSpan.FromSeconds(1));
        NotificationLog sent = NotificationLog.Create(userId, DeliveryChannel.Email, now.AddMinutes(-1), newsId, now.AddDays(-1));
        sent.MarkAsSent(now);
        await SaveAsync(stopped, running, sent);

        // Act
        int count;
        await using (HermesDbContext db = CreateDbContext())
            count = await new NotificationLogRepository(db, new FakeTimeProvider(now)).ReapStalePendingNotificationsAsync(limit);

        // Assert
        Assert.Equal(1, count);
        await using HermesDbContext check = CreateDbContext();
        List<NotificationLog> stored = await check.NotificationLogs.AsNoTracking()
            .Where(log => log.UserId == userId)
            .OrderBy(log => log.ScheduledSlotUtc)
            .ToListAsync();
        Assert.Equal(
            [
                (NotificationStatus.Failed, "Worker lease expired before completion", 1),
                (NotificationStatus.Pending, null, 0),
                (NotificationStatus.Sent, null, 0)
            ],
            stored.Select(log => (log.Status, log.ErrorMessage, log.RetryCount)));
    }

    private async Task SaveAsync(params NotificationLog[] logs)
    {
        await using HermesDbContext db = CreateDbContext();
        db.NotificationLogs.AddRange(logs);
        await db.SaveChangesAsync();
    }

    /// <summary>
    /// Moves the start of a delivery back, as if its worker had stopped without finishing it.
    /// </summary>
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

    private HermesDbContext CreateDbContext(params IInterceptor[] interceptors) =>
        new(new DbContextOptionsBuilder<HermesDbContext>()
            .UseMySql(fixture.ConnectionString, HermesMySqlServerVersionConstants.PinnedMysql84)
            .AddInterceptors(interceptors)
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

    /// <summary>
    /// Runs an action right before the first update.
    /// </summary>
    private sealed class FirstUpdateInterceptor(Func<Task> action) : DbCommandInterceptor
    {
        public bool HasRun { get; private set; }

        public override async ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(
            DbCommand command, CommandEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
        {
            if (!HasRun && command.CommandText.StartsWith("UPDATE", StringComparison.Ordinal))
            {
                HasRun = true;
                await action();
            }

            return result;
        }
    }
}

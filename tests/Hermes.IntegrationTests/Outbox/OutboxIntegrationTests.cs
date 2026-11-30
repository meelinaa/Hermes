using System.Collections.Concurrent;
using System.Text.Json;
using Hermes.Application.Ports.Inbound;
using Hermes.Application.Ports.Outbound.Messaging;
using Hermes.Application.Services.Outbox;
using Hermes.Domain.Entities;
using Hermes.Domain.Events;
using Hermes.Domain.Exceptions;
using Hermes.Domain.ValueObjects;
using Hermes.Infrastructure;
using Hermes.Infrastructure.Adapters.Outbound.Persistence.Data;
using Hermes.IntegrationTests.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;

namespace Hermes.IntegrationTests.Outbox;

/// <summary>
/// Contains integration tests for the outbox with MySQL. Events must not get lost, must not be handled too early or twice,
/// and must not contain personal data. Only the event handlers are replaced.
/// </summary>
[Trait("Integration", "Docker")]
[Collection(nameof(HermesIntegrationCollection))]
public sealed class OutboxIntegrationTests : IAsyncLifetime
{
    private readonly RecordingDispatcher _dispatcher = new();
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 1, 8, 0, 0, TimeSpan.Zero));
    private readonly ServiceProvider _services;

    public OutboxIntegrationTests(MySqlApiFixture fixture)
    {
        ServiceCollection services = new();
        services.AddLogging();
        services.AddSingleton<TimeProvider>(_time);
        services.AddSingleton<IDomainEventDispatcher>(_dispatcher);
        services.AddHermesPersistence(fixture.ConnectionString, HermesMySqlServerVersionConstants.PinnedMysql84);
        services.AddScoped<IOutboxMessageProcessor, OutboxMessageProcessor>();
        _services = services.BuildServiceProvider();
    }

    /// <summary>
    /// The current time for the messages. The worker uses it to leave new messages to the API.
    /// </summary>
    private DateTime Now => _time.GetUtcNow().UtcDateTime;

    /// <summary>
    /// Deletes the messages of other tests, so they cannot influence these tests.
    /// </summary>
    public Task InitializeAsync() => UseDatabaseAsync(db => db.OutboxMessages.ExecuteDeleteAsync());

    public async Task DisposeAsync() => await _services.DisposeAsync();

    /// <summary>
    /// Tests that events are stored and handled right away. They only contain the user's ID, because their messages remain
    /// for a while after the account has been deleted (L16). Previously, they also contained the addresses.
    /// </summary>
    [Fact]
    public async Task Events_Should_BeHandledRightAway_AndNotContainPersonalData()
    {
        // Act: the address changes before and after the first save, when the user gets an ID
        User user = CreateUser();
        user.ChangePrimaryEmail(CreateEmail());
        await UseDatabaseAsync(async db =>
        {
            db.Users.Add(user);
            await db.SaveChangesAsync();
            user.ChangePrimaryEmail(CreateEmail());
            return await db.SaveChangesAsync();
        });

        // Assert
        IDomainEvent[] expectedEvents = [new UserRegisteredEvent(user.Id), new UserEmailChangedEvent(user.Id), new UserEmailChangedEvent(user.Id)];
        Assert.Equal(expectedEvents, _dispatcher.Events);
        List<OutboxMessage> messages = await GetMessagesAsync();
        Assert.Equal(expectedEvents.Select(e => e.GetType().Name).Order(), messages.Select(message => message.Type).Order());
        Assert.All(messages, message =>
        {
            Assert.Equal(JsonSerializer.Serialize(new { UserId = new { user.Id.Value } }), message.Content);
            Assert.Equal((Now, Now), (message.CreatedAtUtc, message.ProcessedAtUtc!.Value));
        });
    }

    /// <summary>
    /// Tests that an event does not get lost if saving fails and is then repeated (M21).
    /// </summary>
    [Fact]
    public async Task Event_Should_NotGetLost_When_SavingIsRepeated()
    {
        // Arrange: another user has the same address
        User otherUser = CreateUser();
        await UseDatabaseAsync(db => SaveNewUserAsync(db, otherUser));
        User user = User.Create("Second", otherUser.Email, "hash");

        // Act: after the first attempt, the other user is deleted
        await using AsyncServiceScope scope = _services.CreateAsyncScope();
        HermesDbContext db = scope.ServiceProvider.GetRequiredService<HermesDbContext>();
        await Assert.ThrowsAsync<EmailAlreadyExistsException>(() => SaveNewUserAsync(db, user));
        await UseDatabaseAsync(other => other.Users.Where(u => u.Id == otherUser.Id).ExecuteDeleteAsync());
        await db.SaveChangesAsync();

        // Assert
        Assert.Single(_dispatcher.Events.OfType<UserRegisteredEvent>(), e => e.UserId == user.Id);
        Assert.Equal(2, (await GetMessagesAsync()).Count);
    }

    /// <summary>
    /// Tests that an event is not handled while the transaction of the caller is still open (M21), because the changes
    /// could still be undone. Once it has been committed, the worker handles the event.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Event_Should_NotBeHandled_BeforeCommit(bool commit)
    {
        // Act
        await UseDatabaseAsync(async db =>
        {
            await using IDbContextTransaction transaction = await db.Database.BeginTransactionAsync();
            await SaveNewUserAsync(db, CreateUser());
            Assert.Empty(_dispatcher.Events);
            await (commit ? transaction.CommitAsync() : transaction.RollbackAsync());
            return 0;
        });

        // Assert
        await MakeMessagesOlderAsync();
        Assert.Equal(commit ? 1 : 0, await RunProcessorAsync());
        Assert.Equal(commit ? 1 : 0, _dispatcher.Events.Count);
    }

    /// <summary>
    /// Tests that two workers never handle the same message when they run at the same time (L16). Meanwhile, new events can
    /// still be stored, so nobody has to wait, e.g. to register.
    /// </summary>
    [Fact]
    public async Task Message_Should_BeHandledOnce_When_TwoWorkersRunAtTheSameTime()
    {
        // Arrange: the first worker is still handling its first message
        await AddMessagesAsync(20);
        TaskCompletionSource release = new(TaskCreationOptions.RunContinuationsAsynchronously);
        _dispatcher.Release = release.Task;
        Task<int> firstWorker = RunProcessorAsync(batchSize: 10);
        await WaitUntilAsync(() => _dispatcher.Events.Count == 1);

        // Act: the second worker either finds other messages or has nothing to do, depending on how MySQL reads the table
        Task<int> secondWorker = RunProcessorAsync(batchSize: 10);
        await WaitUntilAsync(() => secondWorker.IsCompleted || _dispatcher.Events.Count == 2);
        Task<int> registration = UseDatabaseAsync(db =>
        {
            db.OutboxMessages.Add(CreateMessage(1000));
            return db.SaveChangesAsync();
        });
        bool isBlocked = await Task.WhenAny(registration, Task.Delay(TimeSpan.FromSeconds(5))) != registration;
        release.SetResult();

        // Assert: a third run handles the rest
        Assert.Equal(20, await firstWorker + await secondWorker + await RunProcessorAsync(batchSize: 10));
        int[] userIds = [.. _dispatcher.Events.OfType<UserRegisteredEvent>().Select(e => e.UserId.Value).Order()];
        Assert.Equal(Enumerable.Range(1, 20), userIds);
        Assert.False(isBlocked, "Storing new events had to wait for the workers.");
        Assert.Equal(1, await registration);
    }

    /// <summary>
    /// Tests that the worker leaves new messages to the API, which handles them right after saving. Otherwise, both could
    /// handle the same message.
    /// </summary>
    [Fact]
    public async Task Worker_Should_LeaveNewMessagesToApi()
    {
        await UseDatabaseAsync(db =>
        {
            db.OutboxMessages.Add(CreateMessage(1));
            return db.SaveChangesAsync();
        });

        Assert.Equal(0, await RunProcessorAsync());
        await MakeMessagesOlderAsync();
        Assert.Equal(1, await RunProcessorAsync());
    }

    /// <summary>
    /// Tests that a message that cannot be handled is tried five times, keeps its last error, and does not stop the others.
    /// </summary>
    [Fact]
    public async Task Message_Should_BeTriedFiveTimes_When_ItCannotBeHandled()
    {
        // Arrange
        await UseDatabaseAsync(db =>
        {
            db.OutboxMessages.Add(OutboxMessage.Create("UnknownEvent", "{}", Now.AddMinutes(-10)));
            return db.SaveChangesAsync();
        });
        await AddMessagesAsync(1);

        // Act
        int[] processed = [await RunProcessorAsync(), await RunProcessorAsync(), await RunProcessorAsync()];
        for (int i = 0; i < 3; i++)
            await RunProcessorAsync();

        // Assert
        Assert.Equal([1, 0, 0], processed);
        OutboxMessage failed = (await GetMessagesAsync())[0];
        Assert.Equal((5, null), (failed.RetryCount, failed.ProcessedAtUtc));
        Assert.Contains("UnknownEvent", failed.Error);
    }

    /// <summary>
    /// Tests that messages are only deleted after a week, and only if they have been processed or have failed too often.
    /// </summary>
    [Fact]
    public async Task OnlyOldFinishedMessages_Should_BeDeleted()
    {
        // Arrange
        OutboxMessage CreateAged(int userId, int hours, bool isProcessed = false, int failures = 0)
        {
            OutboxMessage message = CreateMessage(userId, Now.AddHours(-hours));
            if (isProcessed)
                message.MarkProcessed(Now);
            for (int i = 0; i < failures; i++)
                message.MarkFailed("Error");
            return message;
        }

        const int WEEK = 7 * 24;
        await UseDatabaseAsync(db =>
        {
            db.OutboxMessages.AddRange(
                CreateAged(1, WEEK + 1, isProcessed: true),
                CreateAged(2, WEEK + 1, failures: 5),
                CreateAged(3, WEEK + 1, failures: 4),
                CreateAged(4, WEEK + 1),
                CreateAged(5, WEEK - 1, isProcessed: true),
                CreateAged(6, WEEK - 1, failures: 5));
            return db.SaveChangesAsync();
        });

        // Act
        await using AsyncServiceScope scope = _services.CreateAsyncScope();
        int deleted = await scope.ServiceProvider.GetRequiredService<IOutboxMessageProcessor>().DeleteFinishedMessagesAsync();

        // Assert
        Assert.Equal(2, deleted);
        int[] userIds =
        [
            .. (await GetMessagesAsync())
                .Select(message => JsonSerializer.Deserialize<UserRegisteredEvent>(message.Content)!.UserId.Value)
                .Order(),
        ];
        Assert.Equal([3, 4, 5, 6], userIds);
    }

    /// <summary>
    /// Tests that saving succeeds if the request is canceled while its events are being handled. At this point, the changes
    /// have already been saved. With an error, the user would try again and, e.g., learn that the address is already in use.
    /// </summary>
    [Fact]
    public async Task Saving_Should_Succeed_When_RequestIsCanceledAfterwards()
    {
        using CancellationTokenSource request = new();
        _dispatcher.OnDispatch = request.Cancel;
        User user = CreateUser();

        int saved = await UseDatabaseAsync(db =>
        {
            db.Users.Add(user);
            return db.SaveChangesAsync(request.Token);
        });

        Assert.Equal(1, saved);
        Assert.NotNull(Assert.Single(await GetMessagesAsync()).ProcessedAtUtc);
    }

    /// <summary>
    /// Tests that changes are not saved if their event cannot be stored. Otherwise, e.g., a new user would never get a
    /// verification mail. Renaming a table waits for open transactions, up to a year by default, so there is a time limit.
    /// </summary>
    [Fact(Timeout = 60_000)]
    public async Task Changes_Should_NotBeSaved_When_EventCannotBeStored()
    {
        // Act: the table for the messages is missing
        User user = CreateUser();
        await UseDatabaseAsync(db => db.Database.ExecuteSqlAsync($"RENAME TABLE outbox_messages TO hidden_messages"));
        try
        {
            await Assert.ThrowsAnyAsync<Exception>(() => UseDatabaseAsync(db => SaveNewUserAsync(db, user)));
        }
        finally
        {
            await UseDatabaseAsync(db => db.Database.ExecuteSqlAsync($"RENAME TABLE hidden_messages TO outbox_messages"));
        }

        // Assert
        Assert.False(await UseDatabaseAsync(db => db.Users.AnyAsync(other => other.Email == user.Email)));
        Assert.Empty(_dispatcher.Events);
    }

    /// <summary>
    /// Tests that the worker saves finished messages when it stops, so it does not handle them again. The others stay
    /// pending, and this does not count as a failure.
    /// </summary>
    [Fact]
    public async Task FinishedMessages_Should_BeSaved_When_WorkerStops()
    {
        // Arrange
        await AddMessagesAsync(3);
        using CancellationTokenSource workerStops = new();
        _dispatcher.OnDispatch = workerStops.Cancel;

        // Act
        await using AsyncServiceScope scope = _services.CreateAsyncScope();
        int processed = await scope.ServiceProvider.GetRequiredService<IOutboxMessageProcessor>()
            .ProcessPendingMessagesAsync(10, workerStops.Token);

        // Assert
        Assert.Equal(1, processed);
        List<OutboxMessage> messages = await GetMessagesAsync();
        Assert.Equal((1, 3), (messages.Count(message => message.ProcessedAtUtc is not null), messages.Count(message => message.RetryCount == 0)));
    }

    /// <summary>
    /// Tests that saving also succeeds if an event cannot be handled. The worker tries again.
    /// </summary>
    [Fact]
    public async Task Saving_Should_Succeed_When_EventCannotBeHandled()
    {
        // Act 1
        _dispatcher.OnDispatch = () => throw new InvalidOperationException("The queue is not available.");
        await UseDatabaseAsync(db => SaveNewUserAsync(db, CreateUser()));

        // Assert 1
        OutboxMessage message = Assert.Single(await GetMessagesAsync());
        Assert.Equal((null, 1, "The queue is not available."), (message.ProcessedAtUtc, message.RetryCount, message.Error));

        // Act and assert 2
        _dispatcher.OnDispatch = () => { };
        await MakeMessagesOlderAsync();
        Assert.Equal(1, await RunProcessorAsync());
    }

    private static Email CreateEmail() => Email.Parse($"outbox-{Guid.NewGuid():N}@integration.hermes");

    private static User CreateUser() => User.Create("Outbox", CreateEmail(), "hash");

    private static Task<int> SaveNewUserAsync(HermesDbContext db, User user)
    {
        db.Users.Add(user);
        return db.SaveChangesAsync();
    }

    private OutboxMessage CreateMessage(int userId, DateTime? createdAtUtc = null) => OutboxMessage.Create(
        nameof(UserRegisteredEvent),
        JsonSerializer.Serialize(new { UserId = new { Value = userId } }),
        createdAtUtc ?? Now);

    /// <summary>
    /// Adds messages for the users 1, 2, 3, and so on, as if the API had stopped before it could handle them.
    /// </summary>
    private async Task AddMessagesAsync(int count)
    {
        await UseDatabaseAsync(db =>
        {
            db.OutboxMessages.AddRange(Enumerable.Range(1, count).Select(userId => CreateMessage(userId)));
            return db.SaveChangesAsync();
        });
        await MakeMessagesOlderAsync();
    }

    private Task<int> MakeMessagesOlderAsync() =>
        UseDatabaseAsync(db => db.OutboxMessages.ExecuteUpdateAsync(setters =>
            setters.SetProperty(message => message.CreatedAtUtc, message => message.CreatedAtUtc.AddMinutes(-5))));

    private Task<List<OutboxMessage>> GetMessagesAsync() =>
        UseDatabaseAsync(db => db.OutboxMessages.AsNoTracking().OrderBy(message => message.CreatedAtUtc).ToListAsync());

    private static async Task WaitUntilAsync(Func<bool> condition)
    {
        for (int i = 0; i < 200 && !condition(); i++)
            await Task.Delay(50);
        Assert.True(condition());
    }

    private async Task<int> RunProcessorAsync(int batchSize = 20)
    {
        await using AsyncServiceScope scope = _services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<IOutboxMessageProcessor>().ProcessPendingMessagesAsync(batchSize);
    }

    private async Task<T> UseDatabaseAsync<T>(Func<HermesDbContext, Task<T>> action)
    {
        await using AsyncServiceScope scope = _services.CreateAsyncScope();
        return await action(scope.ServiceProvider.GetRequiredService<HermesDbContext>());
    }

    /// <summary>
    /// Records all events. It can hold them back to keep their transaction open.
    /// </summary>
    private sealed class RecordingDispatcher : IDomainEventDispatcher
    {
        public ConcurrentQueue<IDomainEvent> Events { get; } = new();

        public Task Release { get; set; } = Task.CompletedTask;

        public Action OnDispatch { get; set; } = () => { };

        public Task DispatchAsync(IDomainEvent domainEvent, CancellationToken cancellationToken = default)
        {
            Events.Enqueue(domainEvent);
            OnDispatch();
            return Release.WaitAsync(cancellationToken);
        }
    }
}

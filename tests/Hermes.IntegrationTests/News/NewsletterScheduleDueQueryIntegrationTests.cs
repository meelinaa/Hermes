namespace Hermes.IntegrationTests.News;

/// <summary>
/// Integration tests for querying due newsletter schedules.
/// </summary>
[Trait("Integration", "Docker")]
[Collection(nameof(HermesIntegrationCollection))]
public sealed class NewsletterScheduleDueQueryIntegrationTests(MySqlApiFixture fixture)
{
    /// <summary>
    /// Verifies that GetDueNewsScheduleForSlotAsync returns only subscription rows that match the target weekday and time.
    /// </summary>
    [Fact]
    public async Task GetDueNewsScheduleForSlotAsync_returns_only_rows_matching_weekday_and_time()
    {
        using IServiceScope scope = fixture.Factory.Services.CreateScope();
        IUserStore users = scope.ServiceProvider.GetRequiredService<IUserStore>();
        INewsletterSubscriptionStore newsStore = scope.ServiceProvider.GetRequiredService<INewsletterSubscriptionStore>();
        INewsletterSchedulerStore scheduler = scope.ServiceProvider.GetRequiredService<INewsletterSchedulerStore>();

        User user = new()
        {
            Id = new Hermes.Domain.ValueObjects.UserId(0),
            Name = "schedule-due-test",
            Email = $"sched-due-{Guid.NewGuid():N}@test.local",
            PasswordHash = "hash",
            IsEmailVerified = true,
        };
        await users.SetUserAsync(user, CancellationToken.None);
        Hermes.Domain.ValueObjects.UserId userId = user.Id;

        NewsletterSubscription mondaySlot = NewsletterSubscription.CreateForUser(userId);
        mondaySlot.AssignDigestSchedule(Hermes.Domain.ValueObjects.ScheduleWindow.EnsureForDigestScheduling([Weekdays.Monday], [new TimeOnly(9, 30)]));
        Assert.True(await newsStore.TrySetNewsAsync(mondaySlot, NewsletterSubscription.MAX_SUBSCRIPTIONS_PER_USER));

        NewsletterSubscription wrongWeekday = NewsletterSubscription.CreateForUser(userId);
        wrongWeekday.AssignDigestSchedule(Hermes.Domain.ValueObjects.ScheduleWindow.EnsureForDigestScheduling([Weekdays.Tuesday], [new TimeOnly(9, 30)]));
        Assert.True(await newsStore.TrySetNewsAsync(wrongWeekday, NewsletterSubscription.MAX_SUBSCRIPTIONS_PER_USER));

        NewsletterSubscription wrongTime = NewsletterSubscription.CreateForUser(userId);
        wrongTime.AssignDigestSchedule(Hermes.Domain.ValueObjects.ScheduleWindow.EnsureForDigestScheduling([Weekdays.Monday], [new TimeOnly(14, 0)]));
        Assert.True(await newsStore.TrySetNewsAsync(wrongTime, NewsletterSubscription.MAX_SUBSCRIPTIONS_PER_USER));

        // Direct INewsletterSubscriptionStore inserts leave NextDigestSlotUtc null, so matching uses the JSON_SEARCH path only;
        // slot UTC bounds still apply to materialized rows and must be supplied.
        DateTime slotStartUtc = new(2026, 5, 4, 7, 0, 0, DateTimeKind.Utc);
        DateTime slotEndUtc = slotStartUtc.AddMinutes(1);

        List<(Domain.ValueObjects.NewsletterId NewsId, Domain.ValueObjects.UserId UserId, DateTime SlotUtc)> due = await scheduler.GetDueNewsScheduleForSlotAsync(
            Weekdays.Monday,
            9,
            30,
            slotStartUtc,
            slotEndUtc,
            CancellationToken.None);

        Assert.Contains((mondaySlot.Id, userId, slotStartUtc), due); // legacy JSON-matched rows use the evaluated slot
        Assert.DoesNotContain(due, d => d.NewsId == wrongWeekday.Id);
        Assert.DoesNotContain(due, d => d.NewsId == wrongTime.Id);
    }

    /// <summary>
    /// Verifies that GetDueNewsScheduleForSlotAsync excludes subscriptions where IsEnabled is false.
    /// </summary>
    [Fact]
    public async Task GetDueNewsScheduleForSlotAsync_excludes_rows_with_IsEnabled_false()
    {
        using IServiceScope scope = fixture.Factory.Services.CreateScope();
        IUserStore users = scope.ServiceProvider.GetRequiredService<IUserStore>();
        INewsletterSubscriptionStore newsStore = scope.ServiceProvider.GetRequiredService<INewsletterSubscriptionStore>();
        INewsletterSchedulerStore scheduler = scope.ServiceProvider.GetRequiredService<INewsletterSchedulerStore>();

        User user = new()
        {
            Id = new Hermes.Domain.ValueObjects.UserId(0),
            Name = "schedule-disabled-test",
            Email = $"sched-off-{Guid.NewGuid():N}@test.local",
            PasswordHash = "hash",
            IsEmailVerified = true,
        };
        await users.SetUserAsync(user, CancellationToken.None);
        Hermes.Domain.ValueObjects.UserId userId = user.Id;

        NewsletterSubscription enabledRow = NewsletterSubscription.CreateForUser(userId);
        enabledRow.AssignDigestSchedule(Hermes.Domain.ValueObjects.ScheduleWindow.EnsureForDigestScheduling([Weekdays.Monday], [new TimeOnly(9, 30)]));
        enabledRow.Enable();
        Assert.True(await newsStore.TrySetNewsAsync(enabledRow, NewsletterSubscription.MAX_SUBSCRIPTIONS_PER_USER));

        NewsletterSubscription disabledRow = NewsletterSubscription.CreateForUser(userId);
        disabledRow.AssignDigestSchedule(Hermes.Domain.ValueObjects.ScheduleWindow.EnsureForDigestScheduling([Weekdays.Monday], [new TimeOnly(9, 30)]));
        disabledRow.Disable();
        Assert.True(await newsStore.TrySetNewsAsync(disabledRow, NewsletterSubscription.MAX_SUBSCRIPTIONS_PER_USER));

        DateTime slotStartUtc = new(2026, 5, 4, 7, 0, 0, DateTimeKind.Utc);
        DateTime slotEndUtc = slotStartUtc.AddMinutes(1);

        List<(Domain.ValueObjects.NewsletterId NewsId, Domain.ValueObjects.UserId UserId, DateTime SlotUtc)> due = await scheduler.GetDueNewsScheduleForSlotAsync(
            Weekdays.Monday,
            9,
            30,
            slotStartUtc,
            slotEndUtc,
            CancellationToken.None);

        Assert.Contains(due, d => d.NewsId == enabledRow.Id && d.UserId == userId);
        Assert.DoesNotContain(due, d => d.NewsId == disabledRow.Id);
    }

    /// <summary>
    /// Verifies that no job is queued for users without a verified email address (H5), both for rows with a stored slot
    /// and for legacy rows that are matched by weekday and time. After verification, both are returned.
    /// </summary>
    [Fact]
    public async Task GetDueNewsScheduleForSlotAsync_excludes_users_with_unverified_email()
    {
        using IServiceScope scope = fixture.Factory.Services.CreateScope();
        IUserStore users = scope.ServiceProvider.GetRequiredService<IUserStore>();
        INewsletterSubscriptionStore newsStore = scope.ServiceProvider.GetRequiredService<INewsletterSubscriptionStore>();
        INewsletterSchedulerStore scheduler = scope.ServiceProvider.GetRequiredService<INewsletterSchedulerStore>();

        User user = new()
        {
            Id = new Hermes.Domain.ValueObjects.UserId(0),
            Name = "schedule-unverified-test",
            Email = $"sched-unverified-{Guid.NewGuid():N}@test.local",
            PasswordHash = "hash",
            IsEmailVerified = false,
        };
        await users.SetUserAsync(user, CancellationToken.None);

        DateTime slotStartUtc = new(2026, 5, 4, 7, 0, 0, DateTimeKind.Utc);
        Hermes.Domain.ValueObjects.ScheduleWindow schedule =
            Hermes.Domain.ValueObjects.ScheduleWindow.EnsureForDigestScheduling([Weekdays.Monday], [new TimeOnly(9, 0)]);

        NewsletterSubscription withStoredSlot = NewsletterSubscription.CreateForUser(user.Id);
        withStoredSlot.AssignDigestSchedule(schedule);
        withStoredSlot.SetNextDigestSlot(slotStartUtc);
        Assert.True(await newsStore.TrySetNewsAsync(withStoredSlot, NewsletterSubscription.MAX_SUBSCRIPTIONS_PER_USER));

        NewsletterSubscription legacyWithoutSlot = NewsletterSubscription.CreateForUser(user.Id);
        legacyWithoutSlot.AssignDigestSchedule(schedule);
        Assert.True(await newsStore.TrySetNewsAsync(legacyWithoutSlot, NewsletterSubscription.MAX_SUBSCRIPTIONS_PER_USER));

        async Task<int[]> GetDueIdsOfUserAsync()
        {
            List<(Domain.ValueObjects.NewsletterId NewsId, Domain.ValueObjects.UserId UserId, DateTime SlotUtc)> due = await scheduler.GetDueNewsScheduleForSlotAsync(Weekdays.Monday, 9, 0, slotStartUtc, slotStartUtc.AddMinutes(1));
            return due.Where(d => d.UserId == user.Id).Select(d => d.NewsId.Value).Order().ToArray();
        }

        Assert.Empty(await GetDueIdsOfUserAsync());

        await fixture.MarkEmailVerifiedAsync(user.Id.Value);
        Assert.Equal([withStoredSlot.Id.Value, legacyWithoutSlot.Id.Value], await GetDueIdsOfUserAsync());
    }

    /// <summary>
    /// Verifies that a subscription whose stored slot was missed (e.g. worker down) is still returned, with its
    /// original slot, while a subscription scheduled after the evaluated slot is not.
    /// Before the fix only slots inside the current minute were selected, so a missed slot was never picked up again.
    /// </summary>
    [Fact]
    public async Task GetDueNewsScheduleForSlotAsync_returns_overdue_rows_with_their_stored_slot()
    {
        using IServiceScope scope = fixture.Factory.Services.CreateScope();
        IUserStore users = scope.ServiceProvider.GetRequiredService<IUserStore>();
        INewsletterSubscriptionStore newsStore = scope.ServiceProvider.GetRequiredService<INewsletterSubscriptionStore>();
        INewsletterSchedulerStore scheduler = scope.ServiceProvider.GetRequiredService<INewsletterSchedulerStore>();

        User user = new()
        {
            Id = new Hermes.Domain.ValueObjects.UserId(0),
            Name = "schedule-overdue-test",
            Email = $"sched-overdue-{Guid.NewGuid():N}@test.local",
            PasswordHash = "hash",
            IsEmailVerified = true,
        };
        await users.SetUserAsync(user, CancellationToken.None);

        DateTime slotStartUtc = new(2026, 5, 4, 7, 0, 0, DateTimeKind.Utc);
        DateTime missedSlotUtc = slotStartUtc.AddMinutes(-15);

        NewsletterSubscription overdue = NewsletterSubscription.CreateForUser(user.Id);
        overdue.AssignDigestSchedule(Hermes.Domain.ValueObjects.ScheduleWindow.EnsureForDigestScheduling([Weekdays.Monday], [new TimeOnly(8, 45)]));
        overdue.SetNextDigestSlot(missedSlotUtc);
        Assert.True(await newsStore.TrySetNewsAsync(overdue, NewsletterSubscription.MAX_SUBSCRIPTIONS_PER_USER));

        NewsletterSubscription future = NewsletterSubscription.CreateForUser(user.Id);
        future.AssignDigestSchedule(Hermes.Domain.ValueObjects.ScheduleWindow.EnsureForDigestScheduling([Weekdays.Monday], [new TimeOnly(9, 5)]));
        future.SetNextDigestSlot(slotStartUtc.AddMinutes(5));
        Assert.True(await newsStore.TrySetNewsAsync(future, NewsletterSubscription.MAX_SUBSCRIPTIONS_PER_USER));

        List<(Domain.ValueObjects.NewsletterId NewsId, Domain.ValueObjects.UserId UserId, DateTime SlotUtc)> due = await scheduler.GetDueNewsScheduleForSlotAsync(
            Weekdays.Monday,
            9,
            0,
            slotStartUtc,
            slotStartUtc.AddMinutes(1),
            CancellationToken.None);

        Assert.Contains((overdue.Id, user.Id, missedSlotUtc), due);
        Assert.DoesNotContain(due, d => d.NewsId == future.Id);
    }
}

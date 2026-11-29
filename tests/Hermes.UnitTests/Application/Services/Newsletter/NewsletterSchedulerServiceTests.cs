using Hermes.Application.Options.Newsletter;
using Hermes.Application.Ports.Inbound;
using Hermes.Application.Ports.Outbound.Messaging;
using Hermes.Application.Ports.Outbound.Persistence;
using Hermes.Application.Services.Newsletter;
using Hermes.Domain.ValueObjects;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Moq;
using Xunit;

namespace Hermes.UnitTests.Application.Services.Newsletter;

/// <summary>
/// Contains unit tests for <see cref="NewsletterSchedulerService"/>,
/// verifying minute-by-minute scheduling, catch-up of missed slots, per-item fault isolation,
/// digest job queuing via <see cref="INewsDigestJobService"/>, and cancellation token forwarding.
/// </summary>
public sealed class NewsletterSchedulerServiceTests
{
    private static Mock<INewsletterScheduleService> ScheduleReturning(params (NewsletterId, UserId, DateTime)[] items)
    {
        Mock<INewsletterScheduleService> schedule = new();
        schedule.Setup(s => s.GetDueItemsAsync(It.IsAny<DateTime>(), It.IsAny<DateTime>(), It.IsAny<DateTime>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(items);
        return schedule;
    }

    private static NewsletterSchedulerService CreateSut(
        INewsletterScheduleService schedule,
        INewsDigestJobService? jobs = null,
        INewsletterSchedulerStore? store = null,
        int maxCatchUpMinutes = 60) =>
        new(
            schedule,
            store ?? Mock.Of<INewsletterSchedulerStore>(),
            jobs ?? Mock.Of<INewsDigestJobService>(),
            NullLogger<NewsletterSchedulerService>.Instance,
            Options.Create(new NewsletterOptions { MaxCatchUpMinutes = maxCatchUpMinutes }));

    private static DateTime CurrentMinuteUtc()
    {
        DateTime now = DateTime.UtcNow;
        return new DateTime(now.Year, now.Month, now.Day, now.Hour, now.Minute, 0, DateTimeKind.Utc);
    }

    /// <summary>
    /// Tests that <see cref="NewsletterSchedulerService.RunAsync"/> queries for due items
    /// and completes gracefully when no items are scheduled.
    /// </summary>
    [Fact]
    public async Task RunAsync_Should_QueryDueProfilesOnce_WhenNothingDue()
    {
        // Arrange
        Mock<INewsletterScheduleService> schedule = ScheduleReturning();
        NewsletterSchedulerService sut = CreateSut(schedule.Object);

        // Act
        await sut.RunAsync();

        // Assert
        schedule.Verify(
            s => s.GetDueItemsAsync(It.IsAny<DateTime>(), It.IsAny<DateTime>(), It.IsAny<DateTime>(), It.IsAny<CancellationToken>()),
            Times.Once);
    }

    /// <summary>
    /// Tests that <see cref="NewsletterSchedulerService.RunAsync"/> forwards the caller's cancellation token
    /// to the underlying schedule evaluation service.
    /// </summary>
    [Fact]
    public async Task RunAsync_Should_ForwardSameCancellationToken_ToScheduleService()
    {
        // Arrange
        CancellationToken? captured = null;
        Mock<INewsletterScheduleService> schedule = new();
        schedule.Setup(s => s.GetDueItemsAsync(It.IsAny<DateTime>(), It.IsAny<DateTime>(), It.IsAny<DateTime>(), It.IsAny<CancellationToken>()))
            .Callback<DateTime, DateTime, DateTime, CancellationToken>((_, _, _, ct) => captured = ct)
            .ReturnsAsync([]);

        NewsletterSchedulerService sut = CreateSut(schedule.Object);
        using CancellationTokenSource cts = new();

        // Act
        await sut.RunAsync(cts.Token);

        // Assert
        Assert.True(captured.HasValue);
        Assert.Equal(cts.Token, captured.Value);
    }

    /// <summary>
    /// Tests that <see cref="NewsletterSchedulerService.RunAsync"/> queues a digest job
    /// for every due newsletter profile, keyed by the slot returned for that profile.
    /// </summary>
    [Fact]
    public async Task RunAsync_Should_EnqueueJobs_ForEveryDueItem()
    {
        // Arrange
        DateTime slot = CurrentMinuteUtc();
        Mock<INewsletterScheduleService> schedule = ScheduleReturning(
            (new NewsletterId(10), new UserId(1), slot),
            (new NewsletterId(11), new UserId(2), slot));
        Mock<INewsDigestJobService> jobs = new();
        NewsletterSchedulerService sut = CreateSut(schedule.Object, jobs.Object);

        // Act
        await sut.RunAsync();

        // Assert
        jobs.Verify(x => x.EnqueueSendNewsDigest(new UserId(1), new NewsletterId(10), slot), Times.Once);
        jobs.Verify(x => x.EnqueueSendNewsDigest(new UserId(2), new NewsletterId(11), slot), Times.Once);
        jobs.Verify(x => x.EnqueueSendNewsDigest(It.IsAny<UserId>(), It.IsAny<NewsletterId>(), It.IsAny<DateTime>()), Times.Exactly(2));
    }

    /// <summary>
    /// Tests that a slot missed within the catch-up window (e.g. worker restart) is still delivered,
    /// keyed by its original slot so repeated runs stay idempotent through the slot reservation.
    /// </summary>
    [Fact]
    public async Task RunAsync_Should_EnqueueWithStoredSlot_When_SlotWasMissedWithinCatchUpWindow()
    {
        // Arrange
        DateTime missedSlot = CurrentMinuteUtc().AddMinutes(-10);
        Mock<INewsletterScheduleService> schedule = ScheduleReturning((new NewsletterId(5), new UserId(3), missedSlot));
        Mock<INewsDigestJobService> jobs = new();
        Mock<INewsletterSchedulerStore> store = new();
        NewsletterSchedulerService sut = CreateSut(schedule.Object, jobs.Object, store.Object, maxCatchUpMinutes: 60);

        // Act
        await sut.RunAsync();

        // Assert
        jobs.Verify(x => x.EnqueueSendNewsDigest(new UserId(3), new NewsletterId(5), missedSlot), Times.Once);
        store.Verify(
            s => s.AdvanceNextDigestSlotAsync(It.IsAny<NewsletterId>(), It.IsAny<UserId>(), It.IsAny<TimeZoneInfo>(), It.IsAny<DateTime>(), It.IsAny<CancellationToken>()),
            Times.Never);
    }

    /// <summary>
    /// Tests that a slot older than the catch-up window is not delivered (stale digest) but rescheduled
    /// to the next regular occurrence, so the subscription does not stay stuck in the past.
    /// </summary>
    [Fact]
    public async Task RunAsync_Should_RescheduleWithoutEnqueue_When_SlotOlderThanCatchUpWindow()
    {
        // Arrange
        DateTime currentMinute = CurrentMinuteUtc();
        DateTime staleSlot = currentMinute.AddHours(-3);
        Mock<INewsletterScheduleService> schedule = ScheduleReturning((new NewsletterId(6), new UserId(4), staleSlot));
        Mock<INewsDigestJobService> jobs = new();
        Mock<INewsletterSchedulerStore> store = new();
        NewsletterSchedulerService sut = CreateSut(schedule.Object, jobs.Object, store.Object, maxCatchUpMinutes: 60);

        // Act
        await sut.RunAsync();

        // Assert
        jobs.Verify(x => x.EnqueueSendNewsDigest(It.IsAny<UserId>(), It.IsAny<NewsletterId>(), It.IsAny<DateTime>()), Times.Never);
        store.Verify(
            s => s.AdvanceNextDigestSlotAsync(
                new NewsletterId(6),
                new UserId(4),
                It.IsAny<TimeZoneInfo>(),
                It.Is<DateTime>(reference => reference < currentMinute.AddMinutes(1) && reference > currentMinute.AddMinutes(-1)),
                It.IsAny<CancellationToken>()),
            Times.Once);
    }

    /// <summary>
    /// Tests that a failure while queuing one subscription is isolated and the remaining subscriptions are still queued.
    /// </summary>
    [Fact]
    public async Task RunAsync_Should_ContinueWithRemainingItems_When_EnqueueFails()
    {
        // Arrange
        DateTime slot = CurrentMinuteUtc();
        Mock<INewsletterScheduleService> schedule = ScheduleReturning(
            (new NewsletterId(20), new UserId(1), slot),
            (new NewsletterId(21), new UserId(2), slot));
        Mock<INewsDigestJobService> jobs = new();
        jobs.Setup(x => x.EnqueueSendNewsDigest(new UserId(1), new NewsletterId(20), slot))
            .Throws(new InvalidOperationException("Hangfire storage unavailable"));
        NewsletterSchedulerService sut = CreateSut(schedule.Object, jobs.Object);

        // Act
        await sut.RunAsync();

        // Assert
        jobs.Verify(x => x.EnqueueSendNewsDigest(new UserId(2), new NewsletterId(21), slot), Times.Once);
    }

    /// <summary>
    /// Tests that <see cref="NewsletterSchedulerService.RunAsync"/> propagates exceptions
    /// thrown by the underlying scheduling service (nothing could be evaluated at all).
    /// </summary>
    [Fact]
    public async Task RunAsync_Should_PropagateExceptions_WhenScheduleServiceFails()
    {
        // Arrange
        Mock<INewsletterScheduleService> schedule = new();
        schedule.Setup(s => s.GetDueItemsAsync(It.IsAny<DateTime>(), It.IsAny<DateTime>(), It.IsAny<DateTime>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new InvalidOperationException("DB connectivity failure"));
        NewsletterSchedulerService sut = CreateSut(schedule.Object);

        // Act & Assert
        await Assert.ThrowsAsync<InvalidOperationException>(() => sut.RunAsync());
    }

    /// <summary>
    /// Tests that when two distributed worker nodes trigger the scheduling loop for the same slot,
    /// each item is enqueued idempotently based on the schedule evaluation query.
    /// </summary>
    [Fact]
    public async Task DistributedScheduler_Should_PreventDuplicateExecution_When_MultipleNodesTriggerSameMinuteSlot()
    {
        // Arrange
        Mock<INewsletterScheduleService> scheduleNode1 = ScheduleReturning((new NewsletterId(42), new UserId(7), CurrentMinuteUtc()));
        Mock<INewsletterScheduleService> scheduleNode2 = ScheduleReturning(); // Node 2 receives empty list as items were claimed
        Mock<INewsDigestJobService> jobs = new();

        NewsletterSchedulerService sut1 = CreateSut(scheduleNode1.Object, jobs.Object);
        NewsletterSchedulerService sut2 = CreateSut(scheduleNode2.Object, jobs.Object);

        // Act: Execute concurrent ticks across node 1 and node 2
        await Task.WhenAll(sut1.RunAsync(), sut2.RunAsync());

        // Assert: Job client was called exactly once for the single due item
        jobs.Verify(x => x.EnqueueSendNewsDigest(It.IsAny<UserId>(), It.IsAny<NewsletterId>(), It.IsAny<DateTime>()), Times.Once);
    }
}

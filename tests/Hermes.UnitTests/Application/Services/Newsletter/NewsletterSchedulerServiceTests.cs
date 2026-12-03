using Hermes.Application.Observability;
using Hermes.Application.Options.Newsletter;
using Hermes.Application.Ports.Inbound;
using Hermes.Application.Ports.Outbound.Messaging;
using Hermes.Application.Ports.Outbound.Persistence;
using Hermes.Application.Services.Newsletter;
using Hermes.Domain.ValueObjects;
using Hermes.UnitTests.TestHelpers;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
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
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 1, 8, 30, 20, TimeSpan.Zero));

    private static Mock<INewsletterScheduleService> ScheduleReturning(params (NewsletterId, UserId, DateTime)[] items)
    {
        Mock<INewsletterScheduleService> schedule = new();
        schedule.Setup(s => s.GetDueItemsAsync(It.IsAny<DateTime>(), It.IsAny<DateTime>(), It.IsAny<DateTime>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(items);
        return schedule;
    }

    private NewsletterSchedulerService CreateSut(
        INewsletterScheduleService schedule,
        INewsDigestJobService? jobs = null,
        INewsletterSchedulerStore? store = null,
        int maxCatchUpMinutes = 60,
        HermesMetrics? metrics = null) =>
        new(
            schedule,
            store ?? Mock.Of<INewsletterSchedulerStore>(),
            jobs ?? Mock.Of<INewsDigestJobService>(),
            NullLogger<NewsletterSchedulerService>.Instance,
            Options.Create(new NewsletterOptions { MaxCatchUpMinutes = maxCatchUpMinutes }),
            _time,
            metrics);

    private static DateTime CurrentMinuteUtc() => new(2026, 12, 1, 8, 30, 0, DateTimeKind.Utc);

    /// <summary>
    /// Tests the current slot around the end of summer time, when the hour from 2:00 to 3:00 occurs twice (L30). If the
    /// scheduler calculated the slot from the local time, it would be an hour too late during the first of these hours. It
    /// would send newsletters an hour early and skip those that are only a minute late.
    /// </summary>
    [Theory]
    [InlineData("2026-10-24T23:59:59.999Z", "23:59", "01:59")]
    [InlineData("2026-10-25T00:00:00Z", "00:00", "02:00")]
    [InlineData("2026-10-25T00:30:20Z", "00:30", "02:30")]
    [InlineData("2026-10-25T01:30:20Z", "01:30", "02:30")]
    [InlineData("2026-03-29T01:00:00Z", "01:00", "03:00")]
    public async Task RunAsync_Should_UseCurrentSlot_When_ClocksChange(string now, string expectedUtc, string expectedLocal)
    {
        // Arrange
        _time.AutoAdvanceAmount = TimeSpan.FromMinutes(5);
        _time.AdjustTime(DateTimeOffset.Parse(now));
        DateTime lateSlot = DateTime.SpecifyKind(DateTimeOffset.Parse(now).UtcDateTime.Date.Add(TimeSpan.Parse(expectedUtc)).AddMinutes(-1), DateTimeKind.Utc);
        Mock<INewsletterScheduleService> schedule = ScheduleReturning((new NewsletterId(1), new UserId(1), lateSlot));
        Mock<INewsDigestJobService> jobs = new();

        // Act
        await CreateSut(schedule.Object, jobs.Object).RunAsync();

        // Assert
        schedule.Verify(s => s.GetDueItemsAsync(
            It.Is<DateTime>(local => $"{local:HH:mm:ss}" == $"{expectedLocal}:00"),
            It.Is<DateTime>(slot => $"{slot:HH:mm:ss}" == $"{expectedUtc}:00" && slot.Kind == DateTimeKind.Utc),
            lateSlot.AddMinutes(2),
            It.IsAny<CancellationToken>()));
        jobs.Verify(j => j.EnqueueSendNewsDigest(new UserId(1), new NewsletterId(1), lateSlot));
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
    /// Tests that the weekday and time are those in Germany. Shortly after midnight, it is still the previous day in UTC.
    /// </summary>
    [Fact]
    public async Task RunAsync_Should_UseLocalDate_When_UtcDateIsDifferent()
    {
        // Arrange
        _time.SetUtcNow(new DateTimeOffset(2026, 12, 6, 23, 30, 0, TimeSpan.Zero));
        Mock<INewsletterScheduleService> schedule = ScheduleReturning();

        // Act
        await CreateSut(schedule.Object).RunAsync();

        // Assert
        schedule.Verify(s => s.GetDueItemsAsync(
            new DateTime(2026, 12, 7, 0, 30, 0), It.IsAny<DateTime>(), It.IsAny<DateTime>(), It.IsAny<CancellationToken>()), Times.Once);
    }

    /// <summary>
    /// Tests that no more newsletters are queued when the worker stops. They are still due after the restart.
    /// </summary>
    [Fact]
    public async Task RunAsync_Should_Stop_When_Canceled()
    {
        // Arrange
        using CancellationTokenSource stop = new();
        DateTime slot = CurrentMinuteUtc();
        Mock<INewsletterScheduleService> schedule = ScheduleReturning(
            (new NewsletterId(30), new UserId(1), slot),
            (new NewsletterId(31), new UserId(2), slot));
        Mock<INewsDigestJobService> jobs = new();
        jobs.Setup(job => job.EnqueueSendNewsDigest(new UserId(1), new NewsletterId(30), slot)).Callback(stop.Cancel);

        // Act & Assert
        await Assert.ThrowsAsync<OperationCanceledException>(() => CreateSut(schedule.Object, jobs.Object).RunAsync(stop.Token));
        jobs.Verify(job => job.EnqueueSendNewsDigest(It.IsAny<UserId>(), It.IsAny<NewsletterId>(), It.IsAny<DateTime>()), Times.Once);
    }

    /// <summary>
    /// Tests that a slot missed within the catch-up window (e.g. worker restart) is still delivered,
    /// keyed by its original slot so repeated runs stay idempotent through the slot reservation.
    /// </summary>
    [Theory]
    [InlineData(10)]
    [InlineData(60)]
    public async Task RunAsync_Should_EnqueueWithStoredSlot_When_SlotWasMissedWithinCatchUpWindow(int minutesLate)
    {
        // Arrange
        DateTime missedSlot = CurrentMinuteUtc().AddMinutes(-minutesLate);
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
    /// to the next regular occurrence, so the subscription does not stay stuck in the past. The current minute is not
    /// skipped.
    /// </summary>
    [Theory]
    [InlineData(61)]
    [InlineData(180)]
    public async Task RunAsync_Should_RescheduleWithoutEnqueue_When_SlotOlderThanCatchUpWindow(int minutesLate)
    {
        // Arrange
        DateTime currentMinute = CurrentMinuteUtc();
        DateTime staleSlot = currentMinute.AddMinutes(-minutesLate);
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
                currentMinute.AddTicks(-1),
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
    /// Tests what each run measures for the dashboard and the alerts: the run itself, also without due newsletters, so an
    /// alert can tell that the scheduler stopped; the queued newsletters; and those that were due too long ago and are
    /// planned again without sending. A newsletter that could not be queued counts as neither.
    /// </summary>
    [Fact]
    public async Task RunAsync_Should_CountRunsQueuedAndMissedNewsletters()
    {
        // Arrange
        using MetricRecorder recorder = new();
        DateTime slot = CurrentMinuteUtc();
        Mock<INewsDigestJobService> jobs = new();
        jobs.Setup(x => x.EnqueueSendNewsDigest(new UserId(4), It.IsAny<NewsletterId>(), It.IsAny<DateTime>()))
            .Throws(new InvalidOperationException("Hangfire storage unavailable"));
        Mock<INewsletterScheduleService> schedule = ScheduleReturning(
            (new NewsletterId(1), new UserId(1), slot),
            (new NewsletterId(2), new UserId(2), slot.AddMinutes(-5)),
            (new NewsletterId(3), new UserId(3), slot.AddMinutes(-61)),
            (new NewsletterId(4), new UserId(4), slot));

        // Act
        await CreateSut(schedule.Object, jobs.Object, maxCatchUpMinutes: 60, metrics: recorder.Metrics).RunAsync();
        await CreateSut(ScheduleReturning().Object, metrics: recorder.Metrics).RunAsync();

        // Assert
        Assert.Equal(["2"], recorder.Get("hermes.scheduler.runs"));
        Assert.Equal(["2"], recorder.Get("hermes.scheduler.queued"));
        Assert.Equal(["1"], recorder.Get("hermes.scheduler.missed"));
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

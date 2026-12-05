namespace Hermes.UnitTests.Application.Services.Newsletter;

/// <summary>
/// Contains unit tests for <see cref="NewsletterDigestLoggingDecorator"/>,
/// verifying atomic slot reservations, duplicate skip, success audits, crash recovery, and quota handling.
/// </summary>
public sealed class NewsletterDigestLoggingDecoratorTests
{
    private static readonly DateTime _slotUtc = new(2026, 11, 30, 8, 0, 0, DateTimeKind.Utc);

    private static INewsletterPorts CreateDefaultNewsStore()
    {
        Mock<INewsletterPorts> mock = new();
        mock.Setup(s => s.GetNewsByIdAsync(It.IsAny<UserId>(), It.IsAny<NewsletterId>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(NewsletterSubscription.CreateForUser(new UserId(1)));
        mock.Setup(s => s.AdvanceNextDigestSlotAsync(
                It.IsAny<NewsletterId>(),
                It.IsAny<UserId>(),
                It.IsAny<TimeZoneInfo>(),
                It.IsAny<DateTime>(),
                It.IsAny<CancellationToken>()))
            .Returns(ValueTask.CompletedTask);
        return mock.Object;
    }

    private static Mock<INotificationLogRepository> CreateLogStore(NotificationLog log)
    {
        Mock<INotificationLogRepository> logs = new();
        logs.Setup(store => store.TryReserveSlotAsync(It.IsAny<NotificationLog>(), It.IsAny<TimeSpan>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(SlotReservationResult.NewReservation(log));
        return logs;
    }

    public static TheoryData<SlotReservationResult> TakenSlots =>
    [
        SlotReservationResult.AlreadySent(),
        SlotReservationResult.AlreadySkipped(),
        SlotReservationResult.ActiveLease(),
        SlotReservationResult.RetryLimitReached()
    ];

    /// <summary>
    /// Tests that nothing is sent if another job handles the newsletter or has already handled it. Its next date is planned
    /// anyway, because the other job may have stopped before it could do that. Otherwise, the scheduler would queue the
    /// newsletter again every minute.
    /// </summary>
    [Theory]
    [MemberData(nameof(TakenSlots), DisableDiscoveryEnumeration = true)]
    public async Task SendAsync_Should_OnlyPlanNextNewsletter_When_SlotIsTaken(SlotReservationResult reservation)
    {
        // Arrange
        Mock<INotificationLogRepository> logs = new();
        logs.Setup(store => store.TryReserveSlotAsync(It.IsAny<NotificationLog>(), It.IsAny<TimeSpan>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(reservation);
        Mock<INewsletterDigestService> inner = new();
        INewsletterPorts newsletters = CreateDefaultNewsStore();
        NewsletterDigestLoggingDecorator sut = new(
            inner.Object,
            logs.Object,
            newsletters,
            newsletters,
            Options.Create(new NewsletterOptions()),
            TimeProvider.System,
            Mock.Of<ILogger<NewsletterDigestLoggingDecorator>>());

        // Act
        Result<bool> result = await sut.SendAsync(new UserId(5), new NewsletterId(10), _slotUtc);

        // Assert
        Assert.Equal((true, false), (result.IsSuccess, result.Value));
        inner.VerifyNoOtherCalls();
        Mock.Get(newsletters).Verify(store => store.AdvanceNextDigestSlotAsync(
            new NewsletterId(10), new UserId(5), It.IsAny<TimeZoneInfo>(), It.IsAny<DateTime>(), It.IsAny<CancellationToken>()), Times.Once);
    }

    /// <summary>
    /// Tests that nothing is sent or logged if the newsletter was deleted after its job was queued (L8).
    /// </summary>
    [Fact]
    public async Task SendAsync_Should_DoNothing_When_NewsletterWasDeleted()
    {
        // Arrange (a mock without setup finds nothing)
        Mock<INotificationLogRepository> logs = new();
        Mock<INewsletterDigestService> inner = new();
        NewsletterDigestLoggingDecorator sut = new(
            inner.Object,
            logs.Object,
            Mock.Of<INewsletterPorts>(),
            Mock.Of<INewsletterPorts>(),
            Options.Create(new NewsletterOptions()),
            TimeProvider.System,
            Mock.Of<ILogger<NewsletterDigestLoggingDecorator>>());

        // Act
        Result<bool> result = await sut.SendAsync(new UserId(1), new NewsletterId(1), _slotUtc);

        // Assert
        Assert.Equal((true, false), (result.IsSuccess, result.Value));
        logs.VerifyNoOtherCalls();
        inner.VerifyNoOtherCalls();
    }

    /// <summary>
    /// Tests that an error is saved and returned, so the job fails as well (L18).
    /// </summary>
    [Fact]
    public async Task SendAsync_Should_SaveError_When_InnerFails()
    {
        // Arrange
        NotificationLog log = NotificationLog.Create(new UserId(1), DeliveryChannel.Email, _slotUtc, new NewsletterId(1), _slotUtc);
        Mock<INotificationLogRepository> logs = CreateLogStore(log);
        Mock<INewsletterDigestService> inner = new();
        inner.Setup(service => service.SendAsync(It.IsAny<UserId>(), It.IsAny<NewsletterId>(), It.IsAny<DateTime>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result.Fail("No template"));
        NewsletterDigestLoggingDecorator sut = new(
            inner.Object,
            logs.Object,
            CreateDefaultNewsStore(),
            CreateDefaultNewsStore(),
            Options.Create(new NewsletterOptions()),
            TimeProvider.System,
            Mock.Of<ILogger<NewsletterDigestLoggingDecorator>>());

        // Act
        Result<bool> result = await sut.SendAsync(new UserId(1), new NewsletterId(1), _slotUtc);

        // Assert
        Assert.Equal("No template", Assert.Single(result.Errors).Message);
        Assert.Equal((NotificationStatus.Failed, "No template"), (log.Status, log.ErrorMessage));
        logs.Verify(store => store.UpdateNotificationLogAsync(log, It.IsAny<CancellationToken>()), Times.Once);
    }

    /// <summary>
    /// Tests that the reason is correct if the worker stops, or if only a part of the delivery was canceled, e.g. a request.
    /// The delivery did not take too long then.
    /// </summary>
    [Theory(Timeout = 10_000)]
    [InlineData(true)]
    [InlineData(false)]
    public async Task SendAsync_Should_ThrowCancellation_When_ItDidNotTakeTooLong(bool workerStops)
    {
        // Arrange
        NotificationLog log = NotificationLog.Create(new UserId(1), DeliveryChannel.Email, _slotUtc, new NewsletterId(1), _slotUtc);
        Mock<INewsletterDigestService> inner = new();
        inner.Setup(service => service.SendAsync(It.IsAny<UserId>(), It.IsAny<NewsletterId>(), It.IsAny<DateTime>(), It.IsAny<CancellationToken>()))
            .Returns(async (UserId _, NewsletterId _, DateTime _, CancellationToken token) =>
            {
                await Task.Delay(Timeout.Infinite, workerStops ? token : new CancellationToken(canceled: true));
                return Result.Ok(true);
            });
        NewsletterDigestLoggingDecorator sut = new(
            inner.Object,
            CreateLogStore(log).Object,
            CreateDefaultNewsStore(),
            CreateDefaultNewsStore(),
            Options.Create(new NewsletterOptions()),
            new FakeTimeProvider(),
            Mock.Of<ILogger<NewsletterDigestLoggingDecorator>>());
        using CancellationTokenSource stop = new();

        // Act
        Task<Result<bool>> sending = sut.SendAsync(new UserId(1), new NewsletterId(1), _slotUtc, stop.Token);
        if (workerStops)
            await stop.CancelAsync();

        // Assert
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => sending);
        Assert.Equal((NotificationStatus.Failed, "Operation canceled"), (log.Status, log.ErrorMessage));
    }

    /// <summary>
    /// Tests that the decorator reserves a pending slot, executes inner send, and updates status to Sent.
    /// </summary>
    [Fact]
    public async Task SendAsync_Should_LogSuccess_WhenInnerSucceeds()
    {
        // Arrange
        NotificationLog createdLog = NotificationLog.Create(new UserId(2), DeliveryChannel.Email, _slotUtc, new NewsletterId(12), _slotUtc);
        Mock<INotificationLogRepository> logs = new();
        logs.Setup(s => s.TryReserveSlotAsync(
                It.IsAny<NotificationLog>(),
                It.IsAny<TimeSpan>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(SlotReservationResult.NewReservation(createdLog));

        logs.Setup(s => s.UpdateNotificationLogAsync(It.IsAny<NotificationLog>(), It.IsAny<CancellationToken>()))
            .Returns(ValueTask.CompletedTask);

        Mock<INewsletterDigestService> inner = new();
        inner.Setup(i => i.SendAsync(It.IsAny<UserId>(), It.IsAny<NewsletterId>(), It.IsAny<DateTime>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result.Ok(true));

        NewsletterDigestLoggingDecorator sut = new NewsletterDigestLoggingDecorator(
            inner.Object,
            logs.Object,
            CreateDefaultNewsStore(),
            CreateDefaultNewsStore(),
            Options.Create(new NewsletterOptions()),
            TimeProvider.System,
            Mock.Of<ILogger<NewsletterDigestLoggingDecorator>>());

        // Act
        Result<bool> result = await sut.SendAsync(new UserId(2), new NewsletterId(12), _slotUtc);

        // Assert
        Assert.True(result.IsSuccess);
        Assert.True(result.Value);
        logs.Verify(l => l.UpdateNotificationLogAsync(It.Is<NotificationLog>(n => n.Status == NotificationStatus.Sent), It.IsAny<CancellationToken>()), Times.Once);
    }

    /// <summary>
    /// Tests that the decorator records a failed notification log entry with error details when an unhandled exception is thrown.
    /// </summary>
    [Fact]
    public async Task SendAsync_Should_LogErrorAndThrow_WhenInnerThrows()
    {
        // Arrange
        NotificationLog createdLog = NotificationLog.Create(new UserId(1), DeliveryChannel.Email, _slotUtc, new NewsletterId(1), _slotUtc);
        Mock<INotificationLogRepository> logs = new();
        logs.Setup(s => s.TryReserveSlotAsync(
                It.IsAny<NotificationLog>(),
                It.IsAny<TimeSpan>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(SlotReservationResult.NewReservation(createdLog));

        logs.Setup(s => s.UpdateNotificationLogAsync(It.IsAny<NotificationLog>(), It.IsAny<CancellationToken>()))
            .Returns(ValueTask.CompletedTask);

        Mock<INewsletterDigestService> inner = new();
        inner.Setup(i => i.SendAsync(It.IsAny<UserId>(), It.IsAny<NewsletterId>(), It.IsAny<DateTime>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new Exception("SMTP unavailable"));

        NewsletterDigestLoggingDecorator sut = new NewsletterDigestLoggingDecorator(
            inner.Object,
            logs.Object,
            CreateDefaultNewsStore(),
            CreateDefaultNewsStore(),
            Options.Create(new NewsletterOptions()),
            TimeProvider.System,
            Mock.Of<ILogger<NewsletterDigestLoggingDecorator>>());

        // Act & Assert
        Exception exception = await Assert.ThrowsAsync<Exception>(() => sut.SendAsync(new UserId(1), new NewsletterId(1), _slotUtc));

        Assert.Equal("SMTP unavailable", exception.Message);
        logs.Verify(l => l.UpdateNotificationLogAsync(It.Is<NotificationLog>(n => n.Status == NotificationStatus.Failed && n.ErrorMessage == "SMTP unavailable"), It.IsAny<CancellationToken>()), Times.Once);
    }

    /// <summary>
    /// Tests that when DailyQuotaExceededException occurs, the decorator catches it terminally, marks log Failed, advances slot, and returns Result.Fail without rethrowing.
    /// </summary>
    [Fact]
    public async Task SendAsync_Should_HandleDailyQuotaExceededTerminally_WithoutRethrowing()
    {
        // Arrange
        NotificationLog createdLog = NotificationLog.Create(new UserId(1), DeliveryChannel.Email, _slotUtc, new NewsletterId(1), _slotUtc);
        Mock<INotificationLogRepository> logs = new();
        logs.Setup(s => s.TryReserveSlotAsync(
                It.IsAny<NotificationLog>(),
                It.IsAny<TimeSpan>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(SlotReservationResult.NewReservation(createdLog));

        logs.Setup(s => s.UpdateNotificationLogAsync(It.IsAny<NotificationLog>(), It.IsAny<CancellationToken>()))
            .Returns(ValueTask.CompletedTask);

        Mock<INewsletterPorts> newsStore = new();
        newsStore.Setup(s => s.GetNewsByIdAsync(It.IsAny<UserId>(), It.IsAny<NewsletterId>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(NewsletterSubscription.CreateForUser(new UserId(1)));
        newsStore.Setup(s => s.AdvanceNextDigestSlotAsync(
                It.IsAny<NewsletterId>(),
                It.IsAny<UserId>(),
                It.IsAny<TimeZoneInfo>(),
                It.IsAny<DateTime>(),
                It.IsAny<CancellationToken>()))
            .Returns(ValueTask.CompletedTask);

        Mock<INewsletterDigestService> inner = new();
        inner.Setup(i => i.SendAsync(It.IsAny<UserId>(), It.IsAny<NewsletterId>(), It.IsAny<DateTime>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new DailyQuotaExceededException("Daily quota exceeded"));

        NewsletterDigestLoggingDecorator sut = new NewsletterDigestLoggingDecorator(
            inner.Object,
            logs.Object,
            newsStore.Object,
            newsStore.Object,
            Options.Create(new NewsletterOptions()),
            TimeProvider.System,
            Mock.Of<ILogger<NewsletterDigestLoggingDecorator>>());

        // Act
        Result<bool> result = await sut.SendAsync(new UserId(1), new NewsletterId(1), _slotUtc);

        // Assert
        Assert.True(result.IsFailed);
        Assert.Contains("Daily quota exceeded", result.Errors[0].Message);
        newsStore.Verify(s => s.AdvanceNextDigestSlotAsync(new NewsletterId(1), new UserId(1), It.IsAny<TimeZoneInfo>(), It.IsAny<DateTime>(), It.IsAny<CancellationToken>()), Times.Once);
        logs.Verify(l => l.UpdateNotificationLogAsync(It.Is<NotificationLog>(n => n.Status == NotificationStatus.Failed), It.IsAny<CancellationToken>()), Times.Once);
    }

    /// <summary>
    /// Tests that a sent newsletter is never marked as failed (M25), neither because the worker stops nor because the
    /// database is not available. Otherwise, the next attempt would send it again.
    /// </summary>
    [Fact]
    public async Task SendAsync_Should_NeverMarkSentNewsletterAsFailed()
    {
        // Arrange
        NotificationLog log = NotificationLog.Create(new UserId(1), DeliveryChannel.Email, _slotUtc, new NewsletterId(1), _slotUtc);
        Mock<INotificationLogRepository> logs = CreateLogStore(log);
        logs.Setup(store => store.UpdateNotificationLogAsync(log, It.IsAny<CancellationToken>()))
            .Throws(new InvalidOperationException("No database"));
        using CancellationTokenSource workerStops = new();
        Mock<INewsletterDigestService> inner = new();
        inner.Setup(service => service.SendAsync(It.IsAny<UserId>(), It.IsAny<NewsletterId>(), It.IsAny<DateTime>(), It.IsAny<CancellationToken>()))
            .Callback(workerStops.Cancel)
            .ReturnsAsync(Result.Ok(true));
        Mock<INewsletterPorts> newsletters = Mock.Get(CreateDefaultNewsStore());
        NewsletterDigestLoggingDecorator sut = new(
            inner.Object,
            logs.Object,
            newsletters.Object,
            newsletters.Object,
            Options.Create(new NewsletterOptions()),
            TimeProvider.System,
            Mock.Of<ILogger<NewsletterDigestLoggingDecorator>>());

        // Act
        await Assert.ThrowsAsync<InvalidOperationException>(
            () => sut.SendAsync(new UserId(1), new NewsletterId(1), _slotUtc, workerStops.Token));

        // Assert
        Assert.Equal(NotificationStatus.Sent, log.Status);
        logs.Verify(store => store.UpdateNotificationLogAsync(log, CancellationToken.None), Times.Once);
        newsletters.Verify(store => store.AdvanceNextDigestSlotAsync(
            new NewsletterId(1), new UserId(1), It.IsAny<TimeZoneInfo>(), It.IsAny<DateTime>(), CancellationToken.None), Times.Once);
    }

    /// <summary>
    /// Tests that a delivery is canceled if it takes too long, so it ends before another job may start it again (M11).
    /// Without the time limit, the test would never end.
    /// </summary>
    [Fact(Timeout = 10_000)]
    public async Task SendAsync_Should_CancelDelivery_When_ItTakesTooLong()
    {
        // Arrange
        NotificationLog log = NotificationLog.Create(new UserId(1), DeliveryChannel.Email, _slotUtc, new NewsletterId(1), _slotUtc);
        Mock<INewsletterDigestService> inner = new();
        inner.Setup(service => service.SendAsync(It.IsAny<UserId>(), It.IsAny<NewsletterId>(), It.IsAny<DateTime>(), It.IsAny<CancellationToken>()))
            .Returns(async (UserId _, NewsletterId _, DateTime _, CancellationToken token) =>
            {
                await Task.Delay(Timeout.Infinite, token);
                return Result.Ok(true);
            });
        FakeTimeProvider time = new();
        NewsletterDigestLoggingDecorator sut = new(
            inner.Object,
            CreateLogStore(log).Object,
            CreateDefaultNewsStore(),
            CreateDefaultNewsStore(),
            Options.Create(new NewsletterOptions()),
            time,
            Mock.Of<ILogger<NewsletterDigestLoggingDecorator>>());

        // Act
        Task<Result<bool>> sending = sut.SendAsync(new UserId(1), new NewsletterId(1), _slotUtc);
        time.Advance(NewsletterDigestLoggingDecorator.MaxPreparationTime - TimeSpan.FromSeconds(1));
        Assert.False(sending.IsCompleted);
        time.Advance(TimeSpan.FromSeconds(1));

        // Assert
        await Assert.ThrowsAsync<TimeoutException>(() => sending);
        Assert.Equal(NotificationStatus.Failed, log.Status);
    }

    /// <summary>
    /// Tests that even the slowest delivery ends before another job may start it again (M11). The remaining 20 seconds are
    /// for closing the connection, which takes up to 5 seconds, and for saving the result.
    /// </summary>
    [Fact]
    public void Lease_Should_LastLongerThanSlowestDelivery()
    {
        TimeSpan slowestDelivery = NewsletterDigestLoggingDecorator.MaxPreparationTime + EmailOptions.MaxTransferTime;

        Assert.InRange(slowestDelivery, TimeSpan.Zero, NewsletterDigestLoggingDecorator.ActiveLeaseGracePeriod - TimeSpan.FromSeconds(20));
        Assert.True(NewsletterDigestLoggingDecorator.ActiveLeaseGracePeriod < StaleNotificationReaperService.StaleThreshold);
    }

    /// <summary>
    /// Tests that the decorator reclaims a stale pending lease from a crashed attempt and delivers the email.
    /// </summary>
    [Fact]
    public async Task SendAsync_Should_ReclaimPendingAndSend_WhenPreviousAttemptCrashed()
    {
        // Arrange
        NotificationLog stalePendingLog = NotificationLog.Create(new UserId(3), DeliveryChannel.Email, _slotUtc.AddMinutes(-2), new NewsletterId(33), _slotUtc);
        Mock<INotificationLogRepository> logs = new();
        logs.Setup(s => s.TryReserveSlotAsync(
                It.IsAny<NotificationLog>(),
                It.IsAny<TimeSpan>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(SlotReservationResult.Reclaimed(stalePendingLog));

        logs.Setup(s => s.UpdateNotificationLogAsync(It.IsAny<NotificationLog>(), It.IsAny<CancellationToken>()))
            .Returns(ValueTask.CompletedTask);

        Mock<INewsletterDigestService> inner = new();
        inner.Setup(i => i.SendAsync(It.IsAny<UserId>(), It.IsAny<NewsletterId>(), It.IsAny<DateTime>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result.Ok(true));

        NewsletterDigestLoggingDecorator sut = new NewsletterDigestLoggingDecorator(
            inner.Object,
            logs.Object,
            CreateDefaultNewsStore(),
            CreateDefaultNewsStore(),
            Options.Create(new NewsletterOptions()),
            TimeProvider.System,
            Mock.Of<ILogger<NewsletterDigestLoggingDecorator>>());

        // Act
        Result<bool> result = await sut.SendAsync(new UserId(3), new NewsletterId(33), _slotUtc);

        // Assert
        Assert.True(result.IsSuccess);
        Assert.True(result.Value);
        inner.Verify(i => i.SendAsync(new UserId(3), new NewsletterId(33), It.IsAny<DateTime>(), It.IsAny<CancellationToken>()), Times.Once);
        logs.Verify(l => l.UpdateNotificationLogAsync(It.Is<NotificationLog>(n => n.Status == NotificationStatus.Sent), It.IsAny<CancellationToken>()), Times.Once);
    }
}

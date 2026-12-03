using FluentResults;
using Hermes.Application.Options.Newsletter;
using Hermes.Application.Ports.Inbound;
using Hermes.Application.Ports.Outbound.Persistence;
using Hermes.Application.Services.Newsletter;
using Hermes.Domain.Entities;
using Hermes.Domain.Enums;
using Hermes.Domain.Exceptions;
using Hermes.Domain.ValueObjects;
using Hermes.UnitTests.TestHelpers;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using Moq;
using Xunit;

namespace Hermes.UnitTests.Application.Services.Newsletter;

/// <summary>
/// What <see cref="NewsletterDigestLoggingDecorator"/> measures for the dashboard and the alerts: the result of each
/// newsletter and how long it took.
/// </summary>
public sealed class NewsletterDigestMetricsTests : IDisposable
{
    private static readonly DateTime Slot = new(2026, 12, 1, 8, 0, 0, DateTimeKind.Utc);

    private readonly FakeTimeProvider _time = new(new DateTimeOffset(Slot.AddSeconds(5)));
    private readonly Mock<INotificationLogRepository> _logs = new();
    private readonly Mock<INewsletterPorts> _subscriptions = new();
    private readonly Mock<INewsletterDigestService> _digest = new();
    private readonly MetricRecorder _recorder = new();

    public NewsletterDigestMetricsTests()
    {
        _subscriptions.Setup(s => s.GetNewsByIdAsync(It.IsAny<UserId>(), It.IsAny<NewsletterId>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(NewsletterSubscription.CreateForUser(new UserId(1)));
        _logs.Setup(logs => logs.TryReserveSlotAsync(It.IsAny<NotificationLog>(), It.IsAny<TimeSpan>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(SlotReservationResult.NewReservation(
                NotificationLog.Create(new UserId(1), DeliveryChannel.Email, Slot, new NewsletterId(2), Slot)));
    }

    /// <summary>
    /// Each result is counted once, with the time from the reservation until the result. Fetching the articles and
    /// sending take 3 seconds here.
    /// </summary>
    [Theory]
    [InlineData(true, "sent")]
    [InlineData(false, "skipped")]
    public async Task SendAsync_Should_CountResultAndDuration(bool isSent, string expected)
    {
        // Arrange
        SetDigest(() =>
        {
            _time.Advance(TimeSpan.FromSeconds(3));
            return Task.FromResult(Result.Ok(isSent));
        });

        // Act
        await CreateSut().SendAsync(new UserId(1), new NewsletterId(2), Slot);

        // Assert
        Assert.Equal([$"1 result={expected}"], _recorder.Get("hermes.newsletters"));
        Assert.Equal([$"3 result={expected}"], _recorder.Get("hermes.newsletter.duration"));
    }

    /// <summary>
    /// Failures are counted however they happen: as a result, as an error, as the end of the daily quota of the news API,
    /// or because the worker stops.
    /// </summary>
    [Theory]
    [InlineData("result")]
    [InlineData("error")]
    [InlineData("quota")]
    [InlineData("canceled")]
    public async Task SendAsync_Should_CountFailure(string failure)
    {
        // Arrange
        SetDigest(() =>
        {
            _time.Advance(TimeSpan.FromSeconds(2));
            return failure switch
            {
                "result" => Task.FromResult(Result.Fail<bool>("no articles service")),
                "error" => throw new HttpRequestException("news API down"),
                "quota" => throw new DailyQuotaExceededException("quota"),
                _ => throw new OperationCanceledException(),
            };
        });

        // Act
        try
        {
            await CreateSut().SendAsync(new UserId(1), new NewsletterId(2), Slot);
        }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException)
        {
            // These reach Hangfire, which tries again.
        }

        // Assert
        Assert.Equal(["1 result=failed"], _recorder.Get("hermes.newsletters"));
        Assert.Equal(["2 result=failed"], _recorder.Get("hermes.newsletter.duration"));
    }

    /// <summary>
    /// A job for a slot that another job already handles, or for a deleted newsletter, sends nothing and is not counted.
    /// Otherwise, the scheduler, which queues overdue slots every minute, would count the same newsletter several times.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task SendAsync_Should_NotCount_When_NothingIsSent(bool isDeleted)
    {
        // Arrange
        if (isDeleted)
        {
            _subscriptions.Setup(s => s.GetNewsByIdAsync(It.IsAny<UserId>(), It.IsAny<NewsletterId>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync((NewsletterSubscription?)null);
        }
        else
        {
            _logs.Setup(logs => logs.TryReserveSlotAsync(It.IsAny<NotificationLog>(), It.IsAny<TimeSpan>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync(SlotReservationResult.ActiveLease());
        }

        // Act
        await CreateSut().SendAsync(new UserId(1), new NewsletterId(2), Slot);

        // Assert
        Assert.Empty(_recorder.Get("hermes.newsletters"));
        Assert.Empty(_recorder.Get("hermes.newsletter.duration"));
        _digest.VerifyNoOtherCalls();
    }

    public void Dispose() => _recorder.Dispose();

    private void SetDigest(Func<Task<Result<bool>>> send) =>
        _digest.Setup(d => d.SendAsync(It.IsAny<UserId>(), It.IsAny<NewsletterId>(), It.IsAny<DateTime>(), It.IsAny<CancellationToken>()))
            .Returns(send);

    private NewsletterDigestLoggingDecorator CreateSut() => new(
        _digest.Object,
        _logs.Object,
        _subscriptions.Object,
        _subscriptions.Object,
        Options.Create(new NewsletterOptions { TimeZoneId = "UTC" }),
        _time,
        NullLogger<NewsletterDigestLoggingDecorator>.Instance,
        _recorder.Metrics);
}

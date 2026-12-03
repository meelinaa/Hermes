using Hermes.UnitTests.TestHelpers;
using FluentResults;
using Hermes.Application.Options.Newsletter;
using Hermes.Application.Ports.Inbound;
using Hermes.Application.Ports.Outbound.Persistence;
using Hermes.Application.Services.Newsletter;
using Hermes.Domain.Entities;
using Hermes.Domain.Enums;
using Hermes.Domain.Services;
using Hermes.Domain.ValueObjects;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using Moq;
using Xunit;

namespace Hermes.UnitTests.Application.Services.Newsletter;

/// <summary>
/// Contains unit tests for what <see cref="NewsletterDigestLoggingDecorator"/> stores after a newsletter: the next slot and
/// the final status.
/// </summary>
public sealed class NewsletterDigestNextSlotTests
{
    private static readonly DateTime _slot = new(2026, 12, 1, 8, 0, 0, DateTimeKind.Utc);

    private readonly Mock<INotificationLogRepository> _logs = new();
    private readonly Mock<INewsletterPorts> _subscriptions = new();
    private readonly NotificationLog _log = NotificationLog.Create(new UserId(1), DeliveryChannel.Email, _slot, new NewsletterId(2), DateTime.UtcNow);

    private async Task SendAsync(string now, bool isSent)
    {
        _subscriptions.Setup(s => s.GetNewsByIdAsync(It.IsAny<UserId>(), It.IsAny<NewsletterId>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(NewsletterSubscription.CreateForUser(new UserId(1)));
        _logs.Setup(logs => logs.TryReserveSlotAsync(It.IsAny<NotificationLog>(), It.IsAny<TimeSpan>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(SlotReservationResult.NewReservation(_log));
        Mock<INewsletterDigestService> digest = new();
        digest.Setup(d => d.SendAsync(It.IsAny<UserId>(), It.IsAny<NewsletterId>(), It.IsAny<DateTime>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result.Ok(isSent));
        NewsletterDigestLoggingDecorator sut = new(
            digest.Object,
            _logs.Object,
            _subscriptions.Object,
            _subscriptions.Object,
            Options.Create(new NewsletterOptions { TimeZoneId = "UTC" }),
            new FakeTimeProvider(DateTimeOffset.Parse($"2026-12-01T{now}Z")),
            NullLogger<NewsletterDigestLoggingDecorator>.Instance);

        Assert.True((await sut.SendAsync(new UserId(1), new NewsletterId(2), _slot)).IsSuccess);
    }

    /// <summary>
    /// Tests which slot comes next after the one at 08:00. A slot in the next minute must not be skipped, even if sending
    /// took until then (M9). Older ones are skipped, so several missed slots cause only one mail (K4). The clock of another
    /// computer can be slightly ahead of this one.
    /// </summary>
    [Theory]
    [InlineData("08:00:05", "08:01")]
    [InlineData("08:00:59.999", "08:01")]
    [InlineData("08:01:00", "08:01")]
    [InlineData("08:01:30", "08:01")]
    [InlineData("08:02:00", "08:02")]
    [InlineData("08:30:10", "08:45")]
    [InlineData("08:45:59", "08:45")]
    [InlineData("07:59:59", "08:01")]
    public async Task SendAsync_Should_ContinueWithNextSlot_ThatIsStillDue(string now, string expectedNextSlot)
    {
        // Arrange
        DateTime? reference = null;
        _subscriptions
            .Setup(s => s.AdvanceNextDigestSlotAsync(
                new NewsletterId(2), new UserId(1), TimeZoneInfo.Utc, It.IsAny<DateTime>(), It.IsAny<CancellationToken>()))
            .Callback((NewsletterId _, UserId _, TimeZoneInfo _, DateTime value, CancellationToken _) => reference = value);

        // Act
        await SendAsync(now, isSent: true);

        // Assert
        TimeOnly[] times = [new(8, 0), new(8, 1), new(8, 2), new(8, 45)];
        DateTime? next = NewsletterNextRunCalculator.ComputeNextOccurrenceUtcAfter(
            Enum.GetValues<Weekdays>(), times, TimeZoneInfo.Utc, Assert.NotNull(reference));
        Assert.Equal($"2026-12-01 {expectedNextSlot}:00", $"{next:yyyy-MM-dd HH:mm:ss}");
    }

    /// <summary>
    /// Tests that a newsletter without articles is stored as skipped (M8). If it stayed pending, it would later be marked as
    /// failed ("Worker lease expired").
    /// </summary>
    [Theory]
    [InlineData(true, "Sent")]
    [InlineData(false, "Skipped")]
    public async Task SendAsync_Should_StoreFinalStatus(bool isSent, string expectedStatus)
    {
        await SendAsync("08:00:05", isSent);

        Assert.Equal(expectedStatus, _log.Status.ToString());
        _logs.Verify(logs => logs.UpdateNotificationLogAsync(_log, It.IsAny<CancellationToken>()), Times.Once);
    }
}

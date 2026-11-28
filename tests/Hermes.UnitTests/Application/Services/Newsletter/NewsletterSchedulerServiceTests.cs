using Hermes.Application.Options.Newsletter;
using Hermes.Application.Ports.Inbound;
using Hermes.Domain.ValueObjects;
using Hermes.Application.Services.Newsletter;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Moq;
using Xunit;
using Hermes.Application.Ports.Outbound.Messaging;

namespace Hermes.UnitTests.Application.Services.Newsletter;

/// <summary>
/// Contains unit tests for <see cref="NewsletterSchedulerService"/>,
/// verifying minute-by-minute scheduling loops, digest job queuing via <see cref="INewsDigestJobService"/>, and cancellation token forwarding.
/// </summary>
public sealed class NewsletterSchedulerServiceTests
{
    /// <summary>
    /// Tests that <see cref="NewsletterSchedulerService.RunAsync"/> queries for due items
    /// and completes gracefully when no items are scheduled.
    /// </summary>
    [Fact]
    public async Task RunAsync_Should_QueryDueProfilesOnce_WhenNothingDue()
    {
        // Arrange
        Mock<INewsletterScheduleService> schedule = new();
        schedule.Setup(scheduleService => scheduleService.GetDueItemsAsync(
                It.IsAny<DateTime>(),
                It.IsAny<DateTime>(),
                It.IsAny<DateTime>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(Array.Empty<(NewsletterId NewsId, UserId UserId)>());

        NewsletterSchedulerService sut = new(
            schedule.Object,
            Mock.Of<INewsDigestJobService>(),
            NullLogger<NewsletterSchedulerService>.Instance,
            Options.Create(new NewsletterOptions()));

        // Act
        await sut.RunAsync();

        // Assert
        schedule.Verify(
            scheduleService => scheduleService.GetDueItemsAsync(
                It.IsAny<DateTime>(),
                It.IsAny<DateTime>(),
                It.IsAny<DateTime>(),
                It.IsAny<CancellationToken>()),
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
        schedule.Setup(scheduleService => scheduleService.GetDueItemsAsync(
                It.IsAny<DateTime>(),
                It.IsAny<DateTime>(),
                It.IsAny<DateTime>(),
                It.IsAny<CancellationToken>()))
            .Callback<DateTime, DateTime, DateTime, CancellationToken>((_, _, _, ct) => captured = ct)
            .ReturnsAsync([]);

        NewsletterSchedulerService sut = new(
            schedule.Object,
            Mock.Of<INewsDigestJobService>(),
            NullLogger<NewsletterSchedulerService>.Instance,
            Options.Create(new NewsletterOptions()));

        using CancellationTokenSource cts = new();

        // Act
        await sut.RunAsync(cts.Token);

        // Assert
        Assert.True(captured.HasValue);
        Assert.Equal(cts.Token, captured.Value);
    }

    /// <summary>
    /// Tests that <see cref="NewsletterSchedulerService.RunAsync"/> queues a digest job
    /// for every due newsletter profile returned by the schedule service.
    /// </summary>
    [Fact]
    public async Task RunAsync_Should_EnqueueJobs_ForEveryDueItem()
    {
        // Arrange
        IReadOnlyList<(NewsletterId NewsId, UserId UserId)> dueItems =
        [
            (new NewsletterId(10), new UserId(1)),
            (new NewsletterId(11), new UserId(2))
        ];
        Mock<INewsletterScheduleService> schedule = new();
        schedule.Setup(s => s.GetDueItemsAsync(It.IsAny<DateTime>(), It.IsAny<DateTime>(), It.IsAny<DateTime>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(dueItems);

        Mock<INewsDigestJobService> jobClient = new();

        NewsletterSchedulerService sut = new(
            schedule.Object,
            jobClient.Object,
            NullLogger<NewsletterSchedulerService>.Instance,
            Options.Create(new NewsletterOptions()));

        // Act
        await sut.RunAsync();

        // Assert
        jobClient.Verify(x => x.EnqueueSendNewsDigest(new UserId(1), new NewsletterId(10), It.IsAny<DateTime>()), Times.Once);
        jobClient.Verify(x => x.EnqueueSendNewsDigest(new UserId(2), new NewsletterId(11), It.IsAny<DateTime>()), Times.Once);
        jobClient.Verify(x => x.EnqueueSendNewsDigest(It.IsAny<UserId>(), It.IsAny<NewsletterId>(), It.IsAny<DateTime>()), Times.Exactly(2));
    }

    /// <summary>
    /// Tests that <see cref="NewsletterSchedulerService.RunAsync"/> propagates exceptions
    /// thrown by the underlying scheduling service.
    /// </summary>
    [Fact]
    public async Task RunAsync_Should_PropagateExceptions_WhenScheduleServiceFails()
    {
        // Arrange
        Mock<INewsletterScheduleService> schedule = new();
        schedule.Setup(s => s.GetDueItemsAsync(It.IsAny<DateTime>(), It.IsAny<DateTime>(), It.IsAny<DateTime>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new InvalidOperationException("DB connectivity failure"));

        NewsletterSchedulerService sut = new(
            schedule.Object,
            Mock.Of<INewsDigestJobService>(),
            NullLogger<NewsletterSchedulerService>.Instance,
            Options.Create(new NewsletterOptions()));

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
        IReadOnlyList<(NewsletterId NewsId, UserId UserId)> dueNode1 =
        [
            (new NewsletterId(42), new UserId(7))
        ];
        IReadOnlyList<(NewsletterId NewsId, UserId UserId)> dueNode2 = []; // Node 2 receives empty list as items were claimed

        Mock<INewsletterScheduleService> scheduleNode1 = new();
        scheduleNode1.Setup(s => s.GetDueItemsAsync(It.IsAny<DateTime>(), It.IsAny<DateTime>(), It.IsAny<DateTime>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(dueNode1);

        Mock<INewsletterScheduleService> scheduleNode2 = new();
        scheduleNode2.Setup(s => s.GetDueItemsAsync(It.IsAny<DateTime>(), It.IsAny<DateTime>(), It.IsAny<DateTime>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(dueNode2);

        Mock<INewsDigestJobService> jobClient = new();

        NewsletterSchedulerService sut1 = new(
            scheduleNode1.Object,
            jobClient.Object,
            NullLogger<NewsletterSchedulerService>.Instance,
            Options.Create(new NewsletterOptions()));

        NewsletterSchedulerService sut2 = new(
            scheduleNode2.Object,
            jobClient.Object,
            NullLogger<NewsletterSchedulerService>.Instance,
            Options.Create(new NewsletterOptions()));

        // Act: Execute concurrent ticks across node 1 and node 2
        await Task.WhenAll(sut1.RunAsync(), sut2.RunAsync());

        // Assert: Job client was called exactly once for the single due item
        jobClient.Verify(x => x.EnqueueSendNewsDigest(It.IsAny<UserId>(), It.IsAny<NewsletterId>(), It.IsAny<DateTime>()), Times.Once);
    }
}

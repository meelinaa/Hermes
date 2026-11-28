using Hermes.Domain.ValueObjects;

namespace Hermes.Application.Ports.Outbound.Messaging;

/// <summary>
/// Outbound port for queuing newsletter digest deliveries as background jobs.
/// </summary>
public interface INewsDigestJobService
{
    /// <summary>
    /// Enqueues a background job that renders and sends the digest for one subscription and slot.
    /// </summary>
    /// <param name="userId">The owner of the subscription.</param>
    /// <param name="newsId">The subscription to deliver.</param>
    /// <param name="digestSlotStartUtc">The UTC start of the scheduler minute slot the delivery belongs to.</param>
    /// <returns>The identifier of the enqueued job, or <see langword="null"/> if it could not be enqueued.</returns>
    string? EnqueueSendNewsDigest(UserId userId, NewsletterId newsId, DateTime digestSlotStartUtc);
}

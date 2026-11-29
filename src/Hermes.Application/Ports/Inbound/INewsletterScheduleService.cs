using Hermes.Domain.ValueObjects;

namespace Hermes.Application.Ports.Inbound;

public interface INewsletterScheduleService
{
    Task<IReadOnlyList<(NewsletterId NewsId, UserId UserId, DateTime SlotUtc)>> GetDueItemsAsync(
        DateTime nowLocal,
        DateTime slotStartUtc,
        DateTime slotEndUtc,
        CancellationToken cancellationToken = default);
}

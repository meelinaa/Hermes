using Hermes.Domain.ValueObjects;

namespace Hermes.Application.Ports.Inbound;

public interface INewsletterScheduleService
{
    Task<IReadOnlyList<(NewsletterId NewsId, UserId UserId)>> GetDueItemsAsync(
        DateTime nowLocal,
        DateTime slotStartUtc,
        DateTime slotEndUtc,
        CancellationToken cancellationToken = default);
}

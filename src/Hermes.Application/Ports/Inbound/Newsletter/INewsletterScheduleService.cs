namespace Hermes.Application.Ports.Inbound.Newsletter;

/// <summary>
/// Inbound port that finds the newsletters that are due.
/// </summary>
public interface INewsletterScheduleService
{
    Task<IReadOnlyList<(NewsletterId NewsId, UserId UserId, DateTime SlotUtc)>> GetDueItemsAsync(
        DateTime nowLocal,
        DateTime slotStartUtc,
        DateTime slotEndUtc,
        CancellationToken cancellationToken = default);
}

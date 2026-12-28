namespace Hermes.Infrastructure.Adapters.Outbound.Persistence.Repositories;

/// <summary>
/// An active newsletter with its planned slot, as <see cref="NewsletterScheduleRepository"/> reads it.
/// </summary>
/// <param name="Id">The newsletter.</param>
/// <param name="UserId">Its owner.</param>
/// <param name="Slot">The planned slot (UTC).</param>
internal sealed record PlannedNewsletterRow(NewsletterId Id, UserId UserId, DateTime Slot);

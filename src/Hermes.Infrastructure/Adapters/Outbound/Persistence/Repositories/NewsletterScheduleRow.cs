namespace Hermes.Infrastructure.Adapters.Outbound.Persistence.Repositories;

/// <summary>
/// The schedule of a newsletter and the time zone of its owner, as <see cref="NewsletterScheduleRepository"/> reads them to
/// plan the next slot.
/// </summary>
/// <param name="SendOnWeekdays">The weekdays.</param>
/// <param name="SendAtTimes">The times on these days.</param>
/// <param name="NextDigestSlotUtc">The planned slot, if any.</param>
/// <param name="TimeZoneId">The time zone of the owner, or <see langword="null"/> for the one of the server.</param>
internal sealed record NewsletterScheduleRow(
    IReadOnlyList<Weekdays> SendOnWeekdays,
    IReadOnlyList<TimeOnly> SendAtTimes,
    DateTime? NextDigestSlotUtc,
    string? TimeZoneId);

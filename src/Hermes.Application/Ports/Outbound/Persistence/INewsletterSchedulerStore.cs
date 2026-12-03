using Hermes.Domain.Enums;
using Hermes.Domain.ValueObjects;

namespace Hermes.Application.Ports.Outbound.Persistence;

/// <summary>
/// Outbound port for background scheduler slot evaluation and digest timestamp advancement.
/// </summary>
public interface INewsletterSchedulerStore
{
    /// <summary>
    /// Retrieves enabled newsletter subscriptions that are due up to the end of the specified slot.
    /// Subscriptions of users without a verified email address are left out, so no job is queued for them.
    /// <list type="bullet">
    /// <item>Rows with a stored <c>NextDigestSlotUtc</c> before <paramref name="slotEndUtc"/> are returned with that stored slot,
    /// including overdue rows whose slot was missed (worker down, late tick). The caller decides whether to catch up or skip.</item>
    /// <item>Legacy rows without <c>NextDigestSlotUtc</c> are matched by weekday/time and returned with <paramref name="slotStartUtc"/>.
    /// The weekday and time are those of the server, so only users without their own time zone are matched. Changing the time
    /// zone plans all subscriptions of a user.</item>
    /// </list>
    /// </summary>
    /// <param name="weekday">The target weekday.</param>
    /// <param name="hour">The target hour in local subscriber timezone.</param>
    /// <param name="minute">The target minute in local subscriber timezone.</param>
    /// <param name="slotStartUtc">The UTC slot start timestamp.</param>
    /// <param name="slotEndUtc">The UTC slot end timestamp.</param>
    /// <param name="cancellationToken">A token to observe while waiting for the async operation to complete.</param>
    /// <returns>Due subscriptions with owner and the UTC slot that identifies the delivery.</returns>
    ValueTask<List<(NewsletterId NewsId, UserId UserId, DateTime SlotUtc)>> GetDueNewsScheduleForSlotAsync(
        Weekdays weekday,
        int hour,
        int minute,
        DateTime slotStartUtc,
        DateTime slotEndUtc,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Advances the next digest slot timestamp for a newsletter subscription. It uses the time zone of the owner, which is read
    /// in the same query, so a change of the time zone at the same moment cannot leave a slot in the old one.
    /// </summary>
    /// <param name="newsId">The newsletter subscription ID.</param>
    /// <param name="userId">The owner user ID.</param>
    /// <param name="newsletterTimeZone">The time zone of the server, for owners without their own.</param>
    /// <param name="referenceUtcExclusive">The reference timestamp for slot calculation.</param>
    /// <param name="cancellationToken">A token to observe while waiting for the async operation to complete.</param>
    /// <returns>A ValueTask representing the asynchronous operation.</returns>
    ValueTask AdvanceNextDigestSlotAsync(
        NewsletterId newsId,
        UserId userId,
        TimeZoneInfo newsletterTimeZone,
        DateTime referenceUtcExclusive,
        CancellationToken cancellationToken = default);
}

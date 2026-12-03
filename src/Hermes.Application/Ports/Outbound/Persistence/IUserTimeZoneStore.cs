using Hermes.Domain.ValueObjects;

namespace Hermes.Application.Ports.Outbound.Persistence;

/// <summary>
/// Stores the time zone of a user.
/// </summary>
public interface IUserTimeZoneStore
{
    /// <summary>
    /// Sets the time zone and plans the next newsletter of each subscription of the user again, in one transaction. The send
    /// times now mean other moments. A newsletter that is already due stays planned, so the worker still sends it.
    /// </summary>
    /// <param name="userId">The user.</param>
    /// <param name="timeZoneId">The IANA name, e.g. "Europe/Berlin".</param>
    /// <param name="timeZone">The time zone with this name.</param>
    /// <param name="nowUtc">The current time in UTC.</param>
    /// <param name="cancellationToken">A cancellation token.</param>
    /// <returns><see langword="false"/> if the user does not exist.</returns>
    ValueTask<bool> TryChangeTimeZoneAsync(
        UserId userId,
        string timeZoneId,
        TimeZoneInfo timeZone,
        DateTime nowUtc,
        CancellationToken cancellationToken = default);
}

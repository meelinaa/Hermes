using FluentResults;
using Hermes.Domain.ValueObjects;

namespace Hermes.Application.Ports.Inbound;

/// <summary>
/// Changes the time zone in which the newsletters of a user arrive.
/// </summary>
public interface IUserTimeZoneService
{
    /// <summary>
    /// Sets the time zone of the user and plans the newsletters again.
    /// </summary>
    /// <param name="userId">The user.</param>
    /// <param name="timeZoneId">An IANA name, e.g. "Europe/Berlin".</param>
    /// <param name="cancellationToken">A cancellation token.</param>
    /// <returns>Success, a <c>ValidationError</c> for an unknown time zone, or a <c>UserNotFoundError</c>.</returns>
    Task<Result> ChangeAsync(UserId userId, string timeZoneId, CancellationToken cancellationToken = default);
}

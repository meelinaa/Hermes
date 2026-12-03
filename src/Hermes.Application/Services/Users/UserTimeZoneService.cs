using FluentResults;
using Hermes.Application.Errors;
using Hermes.Application.Ports.Inbound;
using Hermes.Application.Ports.Outbound.Persistence;
using Hermes.Domain.Services;
using Hermes.Domain.ValueObjects;

namespace Hermes.Application.Services.Users;

/// <summary>
/// Changes the time zone of a user. Without one, the time zone of the server applies (<c>Newsletter:TimeZoneId</c>).
/// </summary>
public sealed class UserTimeZoneService(IUserTimeZoneStore users, TimeProvider timeProvider) : IUserTimeZoneService
{
    /// <inheritdoc />
    public async Task<Result> ChangeAsync(UserId userId, string timeZoneId, CancellationToken cancellationToken = default)
    {
        if (!UserTimeZone.TryFind(timeZoneId, out TimeZoneInfo? timeZone))
            return Result.Fail(new ValidationError($"Unknown time zone '{timeZoneId}'. Use an IANA name, e.g. Europe/Berlin."));

        bool changed = await users.TryChangeTimeZoneAsync(userId, timeZoneId, timeZone, timeProvider.GetUtcNow().UtcDateTime, cancellationToken);
        return changed ? Result.Ok() : Result.Fail(new UserNotFoundError(userId.Value));
    }
}

using Hermes.Application.Ports.Outbound.Persistence;
using Hermes.Domain.ValueObjects;
using Hermes.Infrastructure.Adapters.Outbound.Persistence.Data;
using Microsoft.EntityFrameworkCore;

namespace Hermes.Infrastructure.Adapters.Outbound.Persistence.Repositories;

/// <summary>
/// Reads and changes the two-factor sign-in of a user, in the columns "Authenticator…" of the table "users".
/// </summary>
internal sealed class UserAuthenticatorRepository(HermesDbContext db) : IUserAuthenticatorStore
{
    private const char SEPARATOR = ' ';

    /// <inheritdoc />
    public async ValueTask<AuthenticatorState?> GetAsync(UserId userId, CancellationToken cancellationToken = default)
    {
        var row = await db.Users
            .AsNoTracking()
            .Where(user => user.Id == userId)
            .Select(user => new
            {
                user.AuthenticatorVersion,
                user.AuthenticatorSecret,
                user.AuthenticatorPendingSecret,
                user.AuthenticatorLastTimeStep,
                user.AuthenticatorFailedAttempts,
                user.AuthenticatorLockedUntilUtc,
                user.AuthenticatorRecoveryCodes,
            })
            .SingleOrDefaultAsync(cancellationToken);

        return row is null
            ? null
            : new AuthenticatorState(
                row.AuthenticatorVersion,
                row.AuthenticatorSecret,
                row.AuthenticatorPendingSecret,
                row.AuthenticatorLastTimeStep,
                row.AuthenticatorFailedAttempts,
                row.AuthenticatorLockedUntilUtc is { } lockedUntil ? DateTime.SpecifyKind(lockedUntil, DateTimeKind.Utc) : null,
                row.AuthenticatorRecoveryCodes?.Split(SEPARATOR, StringSplitOptions.RemoveEmptyEntries) ?? []);
    }

    /// <inheritdoc />
    public async ValueTask<bool> TryUpdateAsync(
        UserId userId, int expectedVersion, AuthenticatorState state, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(state);
        string? recoveryCodes = state.RecoveryCodeHashes.Count == 0 ? null : string.Join(SEPARATOR, state.RecoveryCodeHashes);

        // One statement, so the version is checked and increased at the same time.
        int changed = await db.Users
            .Where(user => user.Id == userId && user.AuthenticatorVersion == expectedVersion)
            .ExecuteUpdateAsync(
                setters => setters
                    .SetProperty(user => user.AuthenticatorVersion, expectedVersion + 1)
                    .SetProperty(user => user.AuthenticatorSecret, state.Secret)
                    .SetProperty(user => user.AuthenticatorPendingSecret, state.PendingSecret)
                    .SetProperty(user => user.AuthenticatorLastTimeStep, state.LastTimeStep)
                    .SetProperty(user => user.AuthenticatorFailedAttempts, state.FailedAttempts)
                    .SetProperty(user => user.AuthenticatorLockedUntilUtc, state.LockedUntilUtc)
                    .SetProperty(user => user.AuthenticatorRecoveryCodes, recoveryCodes),
                cancellationToken);
        return changed == 1;
    }
}

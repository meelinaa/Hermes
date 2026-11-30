using Hermes.Domain.Entities;
using Hermes.Domain.ValueObjects;

namespace Hermes.Application.Ports.Outbound.Persistence;

public interface IRefreshTokenRepository
{
    ValueTask AddRefreshTokenAsync(RefreshToken token, CancellationToken cancellationToken = default);
    ValueTask<RefreshToken?> GetRefreshTokenByHashAsync(string tokenHash, CancellationToken cancellationToken = default);
    ValueTask<bool> CompleteRefreshRotationAsync(RefreshToken trackedOld, RefreshToken newToken, CancellationToken cancellationToken = default);

    /// <summary>
    /// Ends the session a refresh token belongs to. If the token has been replaced since (for example by another tab),
    /// its latest successor is revoked. Also works while the token is being replaced. Other sessions are not affected.
    /// </summary>
    /// <param name="userId">The owner of the session.</param>
    /// <param name="tokenHash">The hash of any refresh token of the session.</param>
    /// <param name="cancellationToken">A token to observe while waiting for the async operation to complete.</param>
    /// <returns><see langword="true"/> if the session has ended; <see langword="false"/> if the user has no such token.</returns>
    ValueTask<bool> TryRevokeSessionAsync(UserId userId, string tokenHash, CancellationToken cancellationToken = default);

    /// <summary>
    /// Ends all sessions of a user. Also includes tokens that are being replaced at the same time.
    /// </summary>
    /// <param name="userId">The user whose sessions end.</param>
    /// <param name="cancellationToken">A token to observe while waiting for the async operation to complete.</param>
    ValueTask RevokeAllRefreshTokensForUserAsync(UserId userId, CancellationToken cancellationToken = default);
    ValueTask<List<RefreshToken>> GetAllRefreshTokensForUserAsync(UserId userId, CancellationToken cancellationToken = default);
    ValueTask UpdateTokensAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// Deletes all tokens of sessions that have ended. Until then, also replaced tokens are needed to notice if somebody
    /// uses them again.
    /// </summary>
    /// <param name="nowUtc">The current time in UTC.</param>
    /// <param name="cancellationToken">A token to observe while waiting for the async operation to complete.</param>
    /// <returns>The number of deleted tokens.</returns>
    ValueTask<int> DeleteEndedSessionsAsync(DateTime nowUtc, CancellationToken cancellationToken = default);
}

using System.Data;
using Hermes.Domain.Entities;
using Hermes.Domain.ValueObjects;
using Hermes.Infrastructure.Adapters.Outbound.Persistence.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Hermes.Application.Ports.Outbound.Persistence;

namespace Hermes.Infrastructure.Adapters.Outbound.Persistence.Repositories;

/// <inheritdoc />
public sealed class RefreshTokenRepository(HermesDbContext db, TimeProvider timeProvider) : IRefreshTokenRepository
{
    /// <inheritdoc />
    public async ValueTask<RefreshToken?> GetRefreshTokenByHashAsync(string tokenHash, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrEmpty(tokenHash))
            return null;
        return await db.RefreshTokens
            .Include(refreshToken => refreshToken.User)
            .FirstOrDefaultAsync(
                refreshToken => refreshToken.TokenHash == tokenHash,
                cancellationToken)
            .ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async ValueTask<bool> CompleteRefreshRotationAsync(RefreshToken trackedOld, RefreshToken newToken, CancellationToken cancellationToken = default)
    {
        DateTime utc = timeProvider.GetUtcNow().UtcDateTime;
        int oldId = trackedOld.Id;
        await using IDbContextTransaction transaction = await db.Database.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);

        // Claims the old token first. A parallel request waits here until this transaction has ended, and then changes
        // nothing. Both would otherwise try to store the same successor.
        int claimed = await db.RefreshTokens
            .Where(token => token.Id == oldId && token.RevokedAt == null && token.ExpiresAt > utc)
            .ExecuteUpdateAsync(setters => setters.SetProperty(token => token.RevokedAt, utc), cancellationToken)
            .ConfigureAwait(false);
        if (claimed != 1)
            return false;

        await db.RefreshTokens.AddAsync(newToken, cancellationToken).ConfigureAwait(false);
        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        await db.RefreshTokens
            .Where(token => token.Id == oldId)
            .ExecuteUpdateAsync(setters => setters.SetProperty(token => token.ReplacedByTokenId, newToken.Id), cancellationToken)
            .ConfigureAwait(false);
        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        return true;
    }

    /// <inheritdoc />
    public async ValueTask<bool> TryRevokeSessionAsync(UserId userId, string tokenHash, CancellationToken cancellationToken = default)
    {
        int? tokenId = await db.RefreshTokens
            .Where(refreshToken => refreshToken.UserId == userId && refreshToken.TokenHash == tokenHash)
            .Select(refreshToken => (int?)refreshToken.Id)
            .FirstOrDefaultAsync(cancellationToken)
            .ConfigureAwait(false);
        if (tokenId is null)
            return false;

        DateTime utc = timeProvider.GetUtcNow().UtcDateTime;
        while (tokenId is { } id)
        {
            // Either this update or a parallel rotation wins: if this one does, the rotation fails. Otherwise, the successor follows.
            int revoked = await db.RefreshTokens
                .Where(refreshToken => refreshToken.Id == id && refreshToken.RevokedAt == null)
                .ExecuteUpdateAsync(setters => setters.SetProperty(refreshToken => refreshToken.RevokedAt, utc), cancellationToken)
                .ConfigureAwait(false);
            if (revoked == 1)
                break;

            tokenId = await db.RefreshTokens
                .Where(refreshToken => refreshToken.Id == id)
                .Select(refreshToken => refreshToken.ReplacedByTokenId)
                .FirstOrDefaultAsync(cancellationToken)
                .ConfigureAwait(false);
        }

        return true;
    }

    /// <inheritdoc />
    public async ValueTask AddRefreshTokenAsync(RefreshToken token, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(token);
        await db.RefreshTokens.AddAsync(token, cancellationToken).ConfigureAwait(false);
        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async ValueTask RevokeAllRefreshTokensForUserAsync(UserId userId, CancellationToken cancellationToken = default)
    {
        DateTime utc = timeProvider.GetUtcNow().UtcDateTime;

        // READ COMMITTED: every pass must see the tokens that were committed in the meantime.
        await using IDbContextTransaction transaction = await db.Database
            .BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken)
            .ConfigureAwait(false);

        while (true)
        {
            // Repeated until none is left: a parallel rotation may have replaced a token with a new one.
            List<int> activeIds = await db.RefreshTokens
                .Where(refreshToken => refreshToken.UserId == userId && refreshToken.RevokedAt == null && refreshToken.ExpiresAt > utc)
                .Select(refreshToken => refreshToken.Id)
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false);
            if (activeIds.Count == 0)
                break;

            await db.RefreshTokens
                .Where(refreshToken => activeIds.Contains(refreshToken.Id) && refreshToken.RevokedAt == null)
                .ExecuteUpdateAsync(setters => setters.SetProperty(refreshToken => refreshToken.RevokedAt, utc), cancellationToken)
                .ConfigureAwait(false);
        }

        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async ValueTask<List<RefreshToken>> GetAllRefreshTokensForUserAsync(UserId userId, CancellationToken cancellationToken = default)
    {
        return await db.RefreshTokens
            .Where(t => t.UserId == userId)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async ValueTask UpdateTokensAsync(CancellationToken cancellationToken = default)
    {
        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
    }
}

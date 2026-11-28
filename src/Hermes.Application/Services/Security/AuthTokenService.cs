using System.Security.Cryptography;
using FluentResults;
using Hermes.Application.DTOs.Security;
using Hermes.Application.Errors;
using Hermes.Application.Options.Auth;
using Hermes.Application.Ports.Inbound;
using Hermes.Domain.Entities;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Hermes.Application.Logging;
using Hermes.Domain.ValueObjects;
using Hermes.Application.Ports.Outbound.Persistence;
using Hermes.Application.Ports.Outbound.Security;

namespace Hermes.Application.Services.Security;

/// <summary>
/// Handles issuance, rotation and revocation of JWT access tokens and refresh tokens.
/// </summary>
public sealed class AuthTokenService(
    IRefreshTokenRepository db,
    IJwtTokenProvider jwt,
    IOptions<JwtOptions> options,
    TimeProvider timeProvider,
    ILogger<AuthTokenService> logger) : IAuthTokenService
{
    private readonly JwtOptions _o = options.Value;

    /// <summary>
    /// Issues a new JWT access token and a persisted refresh token for the given user with an absolute session lifetime bound.
    /// </summary>
    public async ValueTask<Result<AuthTokensResultDto>> IssueTokensAsync(UserId userId, string? email, string? name, CancellationToken cancellationToken = default)
    {
        if (userId.Value <= 0)
            return Result.Fail("User ID must be positive.");

        DateTime nowUtc = timeProvider.GetUtcNow().UtcDateTime;
        JwtAccessTokenResultDto access = jwt.Issue(userId, email, name);
        string? plain = CreateRefreshPlain();
        DateTime absoluteExpiresAt = nowUtc.AddDays(_o.MaxSessionDays);
        RefreshToken row = RefreshToken.Create(
            userId,
            RefreshTokenHashUtility.Hash(plain),
            nowUtc.AddDays(_o.RefreshTokenDays),
            nowUtc,
            absoluteExpiresAt);
        await db.AddRefreshTokenAsync(row, cancellationToken).ConfigureAwait(false);
        return Result.Ok(new AuthTokensResultDto(
            access.Token,
            access.ExpiresAtUtc,
            plain,
            new DateTimeOffset(row.ExpiresAt, TimeSpan.Zero)));
    }

    /// <summary>
    /// Rotates an existing active refresh token, issuing a new access/refresh pair and marking the previous token as rotated.
    /// If an already revoked token is presented, detects a potential replay attack, invalidates the entire successor token family, and fails.
    /// Enforces the original session's absolute expiration ceiling across sliding rotations.
    /// </summary>
    /// <param name="refreshTokenPlain">The plain-text refresh token to rotate.</param>
    /// <param name="cancellationToken">A token to observe while waiting for the async operation to complete.</param>
    /// <returns>A result containing new authentication tokens on success, or an error detailing the validation/security failure.</returns>
    public async ValueTask<Result<AuthTokensResultDto>> RotateAsync(string refreshTokenPlain, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(refreshTokenPlain))
            return Result.Fail(new InvalidCredentialsError());

        string? hash = RefreshTokenHashUtility.Hash(refreshTokenPlain.Trim());
        RefreshToken? old = await db.GetRefreshTokenByHashAsync(hash, cancellationToken).ConfigureAwait(false);
        if (old is null || old.User is null)
            return Result.Fail(new InvalidCredentialsError());

        DateTime nowUtc = timeProvider.GetUtcNow().UtcDateTime;

        if (old.ExpiresAt <= nowUtc || (old.AbsoluteExpiresAt != null && old.AbsoluteExpiresAt.Value <= nowUtc))
            return Result.Fail(new InvalidCredentialsError());

        if (old.RevokedAt != null)
        {
            string shortHash = hash.Length > 8 ? hash[..8] + "..." : hash;
            logger.LogReplayDetected(old.UserId.Value, shortHash);
            await RevokeTokenFamilyAsync(old, cancellationToken).ConfigureAwait(false);
            return Result.Fail(new TokenCompromisedError("Invalid token state. Token family revoked."));
        }

        string? newPlain = CreateRefreshPlain();
        DateTime? absoluteExpiresAt = old.AbsoluteExpiresAt ?? nowUtc.AddDays(_o.MaxSessionDays);
        DateTime slidingExpiresAt = nowUtc.AddDays(_o.RefreshTokenDays);
        DateTime effectiveExpiresAt = absoluteExpiresAt.HasValue && slidingExpiresAt > absoluteExpiresAt.Value
            ? absoluteExpiresAt.Value
            : slidingExpiresAt;

        RefreshToken newRow = RefreshToken.Create(
            old.UserId,
            RefreshTokenHashUtility.Hash(newPlain),
            effectiveExpiresAt,
            nowUtc,
            absoluteExpiresAt);
        bool rotated = await db.CompleteRefreshRotationAsync(old, newRow, cancellationToken).ConfigureAwait(false);
        if (!rotated)
            return Result.Fail(new TokenCompromisedError("Token rotation conflict."));

        JwtAccessTokenResultDto access = jwt.Issue(old.User.Id, old.User.Email.Value, old.User.Name);
        return Result.Ok(new AuthTokensResultDto(
            access.Token,
            access.ExpiresAtUtc,
            newPlain,
            new DateTimeOffset(newRow.ExpiresAt, TimeSpan.Zero)));
    }

    /// <summary>
    /// Attempts to revoke a specific refresh token belonging to the given user.
    /// Returns false when the token is not found or does not belong to the user.
    /// </summary>
    public async ValueTask<Result> TryRevokeRefreshForUserAsync(string refreshTokenPlain, UserId userId, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(refreshTokenPlain))
            return Result.Fail("Refresh token cannot be empty.");

        string? hash = RefreshTokenHashUtility.Hash(refreshTokenPlain.Trim());
        RefreshToken? row = await db.GetActiveRefreshTokenByHashAsync(hash, cancellationToken).ConfigureAwait(false);
        if (row is null || row.UserId != userId)
            return Result.Fail("Token not found or does not belong to user.");

        await db.RevokeRefreshTokenAsync(row, cancellationToken).ConfigureAwait(false);
        return Result.Ok();
    }

    /// <summary>
    /// Revokes all refresh tokens for the given user.
    /// </summary>
    public async ValueTask<Result> RevokeAllForUserAsync(UserId userId, CancellationToken cancellationToken = default)
    {
        await db.RevokeAllRefreshTokensForUserAsync(userId, cancellationToken).ConfigureAwait(false);
        return Result.Ok();
    }

    /// <summary>
    /// Traverses the descendant token replacement chain for a compromised token and invalidates all successor tokens.
    /// Prevents stolen tokens from being used by malicious actors.
    /// </summary>
    /// <param name="compromisedToken">The compromised refresh token entity.</param>
    /// <param name="cancellationToken">A token to observe while waiting for the async operation to complete.</param>
    private async Task RevokeTokenFamilyAsync(RefreshToken compromisedToken, CancellationToken cancellationToken)
    {
        DateTime utc = timeProvider.GetUtcNow().UtcDateTime;

        List<RefreshToken> userTokens = await db.GetAllRefreshTokensForUserAsync(compromisedToken.UserId, cancellationToken).ConfigureAwait(false) ?? [];

        var queue = new Queue<RefreshToken>();
        queue.Enqueue(compromisedToken);

        bool changesMade = false;
        while (queue.Count > 0)
        {
            var current = queue.Dequeue();
            if (current.RevokedAt == null)
            {
                current.Revoke(utc);
                changesMade = true;
            }

            if (current.ReplacedByTokenId is { } successorId)
            {
                RefreshToken? successor = userTokens.FirstOrDefault(t => t.Id == successorId);
                if (successor != null)
                    queue.Enqueue(successor);
            }
        }

        if (changesMade)
            await db.UpdateTokensAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>64 bytes cryptographically random, Base64 — opaque high-entropy refresh material.</summary>
    private static string CreateRefreshPlain() => Convert.ToBase64String(RandomNumberGenerator.GetBytes(64));
}

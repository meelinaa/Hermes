using System.Security.Cryptography;
using System.Text;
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
    /// <summary>
    /// How long a replaced refresh token still works. It then returns the same successor again instead of ending the
    /// session, because several tabs may renew the session at the same time, or a response may get lost, e.g. when the page
    /// is reloaded.
    /// </summary>
    public static readonly TimeSpan ReuseInterval = TimeSpan.FromSeconds(30);

    private readonly JwtOptions _o = options.Value;

    /// <summary>
    /// Issues a new JWT access token and a persisted refresh token for the given user with an absolute session lifetime bound.
    /// </summary>
    /// <param name="userId">The user who signed in.</param>
    /// <param name="email">The user's email address.</param>
    /// <param name="name">The user's name.</param>
    /// <param name="passwordVersion">The version of the password that was checked. If the user has a new one in the
    /// meantime, the session cannot be renewed.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>The tokens.</returns>
    public async ValueTask<Result<AuthTokensResultDto>> IssueTokensAsync(
        UserId userId, string? email, string? name, int passwordVersion, CancellationToken cancellationToken = default)
    {
        if (userId.Value <= 0)
            return Result.Fail("User ID must be positive.");

        DateTime nowUtc = timeProvider.GetUtcNow().UtcDateTime;
        JwtAccessTokenResultDto access = jwt.Issue(userId, email, name);
        string? plain = CreateRefreshPlain();
        RefreshToken row = CreateRefreshToken(userId, plain, nowUtc, nowUtc.AddDays(_o.MaxSessionDays), passwordVersion);
        await db.AddRefreshTokenAsync(row, cancellationToken);
        return Result.Ok(new AuthTokensResultDto(
            access.Token,
            access.ExpiresAtUtc,
            plain,
            new DateTimeOffset(row.ExpiresAt, TimeSpan.Zero)));
    }

    /// <summary>
    /// Replaces a refresh token with a new one and issues a new access token. If the token has just been replaced, the same
    /// new refresh token is returned again (see <see cref="ReuseInterval"/>). If it was replaced earlier, or the new one has
    /// already been used, somebody may have stolen it. The whole session then ends. A new password also ends it.
    /// </summary>
    /// <param name="refreshTokenPlain">The refresh token.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>The new tokens, or an error if the session has ended.</returns>
    public async ValueTask<Result<AuthTokensResultDto>> RotateAsync(string refreshTokenPlain, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(refreshTokenPlain))
            return Result.Fail(new InvalidCredentialsError());

        string plain = refreshTokenPlain.Trim();
        string hash = RefreshTokenHashUtility.Hash(plain);
        RefreshToken? old = await db.GetRefreshTokenByHashAsync(hash, cancellationToken);
        if (old?.User is null || old.PasswordVersion != old.User.PasswordVersion)
            return Result.Fail(new InvalidCredentialsError());

        DateTime nowUtc = timeProvider.GetUtcNow().UtcDateTime;
        string successorPlain = CreateSuccessorPlain(plain);

        // Checked before the expiry: a replaced token may also have been stolen if it has expired in the meantime.
        if (old.RevokedAt is { } revokedAt)
        {
            if (nowUtc - revokedAt < ReuseInterval
                && await FindActiveSuccessorAsync(successorPlain, cancellationToken) is { } successor)
                return CreateResult(old.User, successorPlain, successor);

            logger.LogReplayDetected(old.UserId.Value, hash[..8] + "...");
            await RevokeTokenFamilyAsync(old, cancellationToken);
            return Result.Fail(new TokenCompromisedError("Invalid token state. Token family revoked."));
        }

        if (old.IsExpired(timeProvider))
            return Result.Fail(new InvalidCredentialsError());

        RefreshToken newRow = CreateRefreshToken(
            old.UserId, successorPlain, nowUtc, old.AbsoluteExpiresAt ?? nowUtc.AddDays(_o.MaxSessionDays), old.PasswordVersion);
        if (await db.CompleteRefreshRotationAsync(old, newRow, cancellationToken))
            return CreateResult(old.User, successorPlain, newRow);

        // At the same time, another request has replaced the token, or the user has signed out.
        return await FindActiveSuccessorAsync(successorPlain, cancellationToken) is { } parallelSuccessor
            ? CreateResult(old.User, successorPlain, parallelSuccessor)
            : Result.Fail(new TokenCompromisedError("Token rotation conflict."));
    }

    /// <returns>The successor, or <see langword="null"/> if there is none or it is not active any more.</returns>
    private async Task<RefreshToken?> FindActiveSuccessorAsync(string successorPlain, CancellationToken cancellationToken)
    {
        RefreshToken? successor = await db
            .GetRefreshTokenByHashAsync(RefreshTokenHashUtility.Hash(successorPlain), cancellationToken);
        return successor?.IsActive(timeProvider) == true ? successor : null;
    }

    /// <summary>
    /// Creates a refresh token that is never valid longer than the session.
    /// </summary>
    private RefreshToken CreateRefreshToken(
        UserId userId, string plain, DateTime nowUtc, DateTime sessionExpiresAt, int passwordVersion)
    {
        DateTime expiresAt = nowUtc.AddDays(_o.RefreshTokenDays);
        return RefreshToken.Create(
            userId,
            RefreshTokenHashUtility.Hash(plain),
            expiresAt < sessionExpiresAt ? expiresAt : sessionExpiresAt,
            nowUtc,
            sessionExpiresAt,
            passwordVersion);
    }

    private Result<AuthTokensResultDto> CreateResult(User user, string refreshTokenPlain, RefreshToken refreshToken)
    {
        JwtAccessTokenResultDto access = jwt.Issue(user.Id, user.Email.Value, user.Name);
        return Result.Ok(new AuthTokensResultDto(
            access.Token,
            access.ExpiresAtUtc,
            refreshTokenPlain,
            new DateTimeOffset(refreshToken.ExpiresAt, TimeSpan.Zero)));
    }

    /// <summary>
    /// Ends the session the given refresh token belongs to, even if the token has been replaced since.
    /// Fails if the user has no such token.
    /// </summary>
    public async ValueTask<Result> TryRevokeRefreshForUserAsync(string refreshTokenPlain, UserId userId, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(refreshTokenPlain))
            return Result.Fail("Refresh token cannot be empty.");

        string hash = RefreshTokenHashUtility.Hash(refreshTokenPlain.Trim());
        bool revoked = await db.TryRevokeSessionAsync(userId, hash, cancellationToken);
        return revoked ? Result.Ok() : Result.Fail("Token not found or does not belong to user.");
    }

    /// <summary>
    /// Revokes all refresh tokens for the given user.
    /// </summary>
    public async ValueTask<Result> RevokeAllForUserAsync(UserId userId, CancellationToken cancellationToken = default)
    {
        await db.RevokeAllRefreshTokensForUserAsync(userId, cancellationToken);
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

        List<RefreshToken> userTokens = await db.GetAllRefreshTokensForUserAsync(compromisedToken.UserId, cancellationToken);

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
            await db.UpdateTokensAsync(cancellationToken);
    }

    /// <summary>
    /// Calculates the successor from the current token and a secret key. So repeated requests get the same successor,
    /// although only hashes are stored. Without the key, nobody can calculate it from a stolen token.
    /// </summary>
    private string CreateSuccessorPlain(string refreshTokenPlain)
    {
        // Derived, so this key has nothing in common with the one that signs access tokens.
        byte[] key = HKDF.DeriveKey(
            HashAlgorithmName.SHA256, Encoding.UTF8.GetBytes(_o.SigningKey), outputLength: 64, info: "refresh token successor"u8.ToArray());
        return Convert.ToBase64String(HMACSHA512.HashData(key, Encoding.UTF8.GetBytes(refreshTokenPlain)));
    }

    /// <summary>64 bytes cryptographically random, Base64 — opaque high-entropy refresh material.</summary>
    private static string CreateRefreshPlain() => Convert.ToBase64String(RandomNumberGenerator.GetBytes(64));
}

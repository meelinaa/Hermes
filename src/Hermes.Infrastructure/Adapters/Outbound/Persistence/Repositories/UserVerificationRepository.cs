using System.Data;
using Hermes.Domain.Entities;
using Hermes.Domain.Enums;
using Hermes.Domain.Exceptions;
using Hermes.Domain.Services;
using Hermes.Infrastructure.Adapters.Outbound.Persistence.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using EmailAddress = Hermes.Domain.ValueObjects.Email;
using Hermes.Domain.ValueObjects;
using Hermes.Application.Ports.Outbound.Persistence;

namespace Hermes.Infrastructure.Adapters.Outbound.Persistence.Repositories;

/// <summary>
/// Verification codes, links for a new password, and the limits of the mails that send them.
/// </summary>
internal sealed class UserVerificationRepository(HermesDbContext db) : IUserVerificationStore
{
    /// <inheritdoc />
    public async ValueTask<VerificationMailReservation> TryReserveVerificationMailAsync(
        UserId userId,
        EmailAddress recipient,
        string verificationCode,
        DateTime expiresAtUtc,
        DateTime nowUtc,
        CancellationToken cancellationToken = default)
    {
        if (userId.Value <= 0)
            throw new ArgumentOutOfRangeException(nameof(userId), userId.Value, "User id must be greater than zero.");
        if (string.IsNullOrWhiteSpace(verificationCode))
            throw new ArgumentException("Verification code is required.", nameof(verificationCode));

        string code = verificationCode.Trim();
        DateTime expires = DateTime.SpecifyKind(expiresAtUtc, DateTimeKind.Utc);

        // The new code starts with a fresh number of attempts.
        return await TryReserveMailAsync(userId, recipient, VerificationMailKind.EmailVerification, nowUtc,
            token => db.Users
                .Where(userEntity => userEntity.Id == userId)
                .ExecuteUpdateAsync(setters => setters
                    .SetProperty(userEntity => userEntity.TwoFactorCode, code)
                    .SetProperty(userEntity => userEntity.TwoFactorExpiry, expires)
                    .SetProperty(userEntity => userEntity.VerificationFailedAttempts, 0),
                    token),
            cancellationToken);
    }

    /// <inheritdoc />
    public async ValueTask<VerificationMailReservation> TryReservePasswordResetMailAsync(
        UserId userId,
        EmailAddress recipient,
        string tokenHash,
        DateTime expiresAtUtc,
        DateTime nowUtc,
        CancellationToken cancellationToken = default)
    {
        if (userId.Value <= 0)
            throw new ArgumentOutOfRangeException(nameof(userId), userId.Value, "User id must be greater than zero.");
        ArgumentException.ThrowIfNullOrWhiteSpace(tokenHash);

        DateTime expires = DateTime.SpecifyKind(expiresAtUtc, DateTimeKind.Utc);
        return await TryReserveMailAsync(userId, recipient, VerificationMailKind.PasswordReset, nowUtc,
            token => db.Users
                .Where(userEntity => userEntity.Id == userId)
                .ExecuteUpdateAsync(setters => setters
                    .SetProperty(userEntity => userEntity.PasswordResetTokenHash, tokenHash)
                    .SetProperty(userEntity => userEntity.PasswordResetExpiresAtUtc, expires),
                    token),
            cancellationToken);
    }

    /// <inheritdoc />
    public async ValueTask<bool> TryCompletePasswordResetAsync(
        UserId userId,
        string checkedTokenHash,
        string passwordHash,
        DateTime nowUtc,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(checkedTokenHash);
        ArgumentException.ThrowIfNullOrWhiteSpace(passwordHash);

        // Conditional on the link, so it works only once. The new password version ends all sessions. The user could read
        // the mail, so the address is verified, and a pending verification code is not needed any more.
        return await db.Users
            .Where(userEntity => userEntity.Id == userId
                && userEntity.PasswordResetTokenHash == checkedTokenHash
                && userEntity.PasswordResetExpiresAtUtc > nowUtc)
            .ExecuteUpdateAsync(setters => setters
                .SetProperty(userEntity => userEntity.PasswordHash, passwordHash)
                .SetProperty(userEntity => userEntity.PasswordVersion, userEntity => userEntity.PasswordVersion + 1)
                .SetProperty(userEntity => userEntity.PasswordResetTokenHash, (string?)null)
                .SetProperty(userEntity => userEntity.PasswordResetExpiresAtUtc, (DateTime?)null)
                .SetProperty(userEntity => userEntity.IsEmailVerified, true)
                .SetProperty(userEntity => userEntity.TwoFactorCode, (string?)null)
                .SetProperty(userEntity => userEntity.TwoFactorExpiry, (DateTime?)null)
                .SetProperty(userEntity => userEntity.VerificationFailedAttempts, 0),
                cancellationToken) == 1;
    }

    /// <summary>
    /// Records a mail with a secret and stores the secret's hash, but only if the user still has the address and the limits
    /// of this kind allow another mail. Parallel calls for the same user run one after another.
    /// </summary>
    private async ValueTask<VerificationMailReservation> TryReserveMailAsync(
        UserId userId,
        EmailAddress recipient,
        VerificationMailKind kind,
        DateTime nowUtc,
        Func<CancellationToken, Task> storeSecretAsync,
        CancellationToken cancellationToken)
    {
        // READ COMMITTED: after waiting for the lock, the limit check must include mails that were recorded in the meantime.
        await using IDbContextTransaction transaction = await db.Database
            .BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken);

        // Locks the user's row until the transaction ends, so reservations for the same user run one after another.
        // This also covers the address: only one user can have it at a time, and it cannot change while the row is locked.
        List<string> lockedEmails = await db.Database
            .SqlQuery<string>($"SELECT Email FROM users WHERE Id = {userId.Value} FOR UPDATE")
            .ToListAsync(cancellationToken);

        if (lockedEmails.Count == 0 || EmailAddress.Parse(lockedEmails[0]) != recipient)
            return VerificationMailReservation.AddressChanged();

        TimeSpan? waitTime = await GetVerificationMailWaitTimeAsync(userId, recipient, nowUtc, cancellationToken, kind);
        if (waitTime is { } retryAfter)
            return VerificationMailReservation.LimitReached(retryAfter);

        VerificationMail mail = VerificationMail.Create(userId, recipient, nowUtc, kind);
        await db.VerificationMails.AddAsync(mail, cancellationToken);
        await db.SaveChangesAsync(cancellationToken);

        await storeSecretAsync(cancellationToken);

        await transaction.CommitAsync(cancellationToken);
        return VerificationMailReservation.Reserved(mail.Id);
    }

    /// <inheritdoc />
    public async ValueTask ReleaseVerificationMailAsync(long mailId, CancellationToken cancellationToken = default) =>
        await db.VerificationMails
            .Where(mail => mail.Id == mailId)
            .ExecuteDeleteAsync(cancellationToken);

    /// <inheritdoc />
    public async ValueTask<TimeSpan?> GetVerificationMailWaitTimeAsync(
        UserId userId,
        EmailAddress recipient,
        DateTime nowUtc,
        CancellationToken cancellationToken = default,
        VerificationMailKind kind = VerificationMailKind.EmailVerification)
    {
        DateTime windowStartUtc = nowUtc - VerificationMailLimit.Window;
        string recipientHash = VerificationMail.HashRecipient(recipient);

        // Two queries, so each one can use its own index.
        List<DateTime> sentByUser = await db.VerificationMails
            .Where(mail => mail.Kind == kind && mail.UserId == userId && mail.SentAtUtc > windowStartUtc)
            .Select(mail => mail.SentAtUtc)
            .ToListAsync(cancellationToken);
        List<DateTime> sentToRecipient = await db.VerificationMails
            .Where(mail => mail.Kind == kind && mail.RecipientHash == recipientHash && mail.SentAtUtc > windowStartUtc)
            .Select(mail => mail.SentAtUtc)
            .ToListAsync(cancellationToken);

        // Both limits must allow the mail, so the longer wait time counts (null if there is none).
        TimeSpan?[] waitTimes =
        [
            VerificationMailLimit.GetWaitTime(sentByUser, nowUtc),
            VerificationMailLimit.GetWaitTime(sentToRecipient, nowUtc)
        ];
        return waitTimes.Max();
    }

    /// <inheritdoc />
    public async ValueTask<int> DeleteVerificationMailsUpToAsync(DateTime cutoffUtc, CancellationToken cancellationToken = default) =>
        await db.VerificationMails
            .Where(mail => mail.SentAtUtc <= cutoffUtc)
            .ExecuteDeleteAsync(cancellationToken);

    /// <inheritdoc />
    public async ValueTask<bool> TryCompleteUserEmailVerificationAsync(
        UserId userId,
        string checkedVerificationCode,
        CancellationToken cancellationToken = default)
    {
        if (userId.Value <= 0)
            throw new ArgumentOutOfRangeException(nameof(userId), userId.Value, "User id must be greater than zero.");
        ArgumentException.ThrowIfNullOrWhiteSpace(checkedVerificationCode);

        // Only while the checked code is still stored. Otherwise, it was replaced, or the address has changed.
        int updated = await db.Users
            .Where(userEntity => userEntity.Id == userId && userEntity.TwoFactorCode == checkedVerificationCode)
            .ExecuteUpdateAsync(setters => setters
                .SetProperty(userEntity => userEntity.IsEmailVerified, true)
                .SetProperty(userEntity => userEntity.TwoFactorCode, (string?)null)
                .SetProperty(userEntity => userEntity.TwoFactorExpiry, (DateTime?)null)
                .SetProperty(userEntity => userEntity.VerificationFailedAttempts, 0),
                cancellationToken);
        return updated == 1;
    }

    /// <inheritdoc />
    public async ValueTask<bool> TryConsumeVerificationAttemptAsync(UserId userId, int maxAttempts, CancellationToken cancellationToken = default)
    {
        if (userId.Value <= 0)
            throw new ArgumentOutOfRangeException(nameof(userId), userId.Value, "User id must be greater than zero.");
        ArgumentOutOfRangeException.ThrowIfLessThan(maxAttempts, 1);

        // Conditional increment: concurrent requests cannot both pass the limit check.
        int updated = await db.Users
            .Where(u => u.Id == userId && u.TwoFactorCode != null && u.VerificationFailedAttempts < maxAttempts)
            .ExecuteUpdateAsync(setters => setters.SetProperty(u => u.VerificationFailedAttempts, u => u.VerificationFailedAttempts + 1), cancellationToken);
        return updated == 1;
    }
}

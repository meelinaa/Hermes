using System.Data;
using Hermes.Application.DTOs.User;
using Hermes.Domain.Entities;
using Hermes.Domain.Enums;
using Hermes.Domain.Exceptions;
using Hermes.Domain.Services;
using Hermes.Infrastructure.Adapters.Outbound.Persistence.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Storage;
using EmailAddress = Hermes.Domain.ValueObjects.Email;
using Hermes.Domain.ValueObjects;
using Hermes.Application.Ports.Outbound.Persistence;

namespace Hermes.Infrastructure.Adapters.Outbound.Persistence.Repositories;

/// <inheritdoc />
internal sealed class UserRepository(HermesDbContext db) : IUserRepository
{
    /// <inheritdoc />
    public async ValueTask SetUserAsync(User user, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(user);
        if (user.Id.Value != 0)
            throw new ArgumentException("New users must have id 0 before insert.", nameof(user));

        bool exists = await db.Users.AsNoTracking()
            .AnyAsync(userEntity => userEntity.Email == user.Email, cancellationToken);
        if (exists)
            throw new EmailAlreadyExistsException();

        await db.Users.AddAsync(user, cancellationToken);
        await db.SaveChangesAsync(cancellationToken);
    }

    /// <inheritdoc />
    public async ValueTask<UserScopeDto?> GetUserByEmailAsync(string email, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(email))
            throw new ArgumentException("Email cannot be empty.", nameof(email));

        EmailAddress normalized = EmailAddress.Parse(email);
        User? user = await db.Users.AsNoTracking()
            .FirstOrDefaultAsync(userEntity => userEntity.Email == normalized, cancellationToken);

        return user is null ? null : MapToUserScope(user);
    }

    /// <inheritdoc />
    public async ValueTask<UserScopeDto?> GetUserByIdAsync(UserId id, CancellationToken cancellationToken = default)
    {
        if (id.Value <= 0)
            throw new ArgumentOutOfRangeException(nameof(id), id.Value, "User id must be greater than zero.");

        User? user = await db.Users.AsNoTracking()
            .FirstOrDefaultAsync(userEntity => userEntity.Id == id, cancellationToken);
        return user is null ? null : MapToUserScope(user);
    }

    /// <inheritdoc />
    public async ValueTask<User?> GetUserEntityForAuthenticationByEmailAsync(string email, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(email))
            return null;

        EmailAddress normalized = EmailAddress.Parse(email);

        User? user = await db.Users.AsNoTracking()
            .FirstOrDefaultAsync(userEntity => userEntity.Email == normalized, cancellationToken);

        return user;
    }

    /// <inheritdoc />
    public async ValueTask<User?> GetUserEntityForAuthenticationByIdAsync(UserId id, CancellationToken cancellationToken = default)
    {
        if (id.Value <= 0)
            throw new ArgumentOutOfRangeException(nameof(id), id.Value, "User id must be greater than zero.");

        User? user = await db.Users
            .AsNoTracking()
            .FirstOrDefaultAsync(userEntity => userEntity.Id == id, cancellationToken);
        return user;
    }

    /// <inheritdoc />
    public async ValueTask ReplacePasswordHashAsync(
        UserId userId, string oldHash, string newHash, CancellationToken cancellationToken = default) =>
        await db.Users
            .Where(user => user.Id == userId && user.PasswordHash == oldHash)
            .ExecuteUpdateAsync(setters => setters.SetProperty(user => user.PasswordHash, newHash), cancellationToken);

    /// <inheritdoc />
    public async ValueTask<User?> GetUserEntityByIdAsync(UserId id, CancellationToken cancellationToken = default)
    {
        if (id.Value <= 0)
            return null;
        return await db.Users.AsNoTracking()
            .FirstOrDefaultAsync(userEntity => userEntity.Id == id, cancellationToken);
    }

    /// <inheritdoc />
    public async ValueTask RenameUserAsync(UserId userId, string name, CancellationToken cancellationToken = default) =>
        await db.Users
            .Where(user => user.Id == userId)
            .ExecuteUpdateAsync(setters => setters.SetProperty(user => user.Name, name), cancellationToken);

    /// <inheritdoc />
    public async ValueTask<User?> GetUserForUpdateAsync(UserId userId, CancellationToken cancellationToken = default) =>
        await db.Users.FirstOrDefaultAsync(user => user.Id == userId, cancellationToken);

    /// <inheritdoc />
    public async ValueTask<bool> TryUpdateUserAsync(User user, CancellationToken cancellationToken = default)
    {
        EntityEntry<User> entry = db.Entry(user);
        if (entry.State == EntityState.Detached)
            throw new ArgumentException($"The user must be loaded with {nameof(GetUserForUpdateAsync)}.", nameof(user));

        if (entry.Property(userEntity => userEntity.Email).IsModified)
        {
            // EF only writes columns that differ from the loaded values. If a parallel request verifies the old address
            // between load and save, "unverified" looks unchanged here and the new address would end up verified.
            // So the reset is always written in the same statement as the new address.
            entry.Property(userEntity => userEntity.IsEmailVerified).IsModified = true;
            entry.Property(userEntity => userEntity.TwoFactorCode).IsModified = true;
            entry.Property(userEntity => userEntity.TwoFactorExpiry).IsModified = true;
            entry.Property(userEntity => userEntity.VerificationFailedAttempts).IsModified = true;
        }

        try
        {
            await db.SaveChangesAsync(cancellationToken);
            return true;
        }
        catch (DbUpdateConcurrencyException)
        {
            // Otherwise, loading the user again would return the same outdated one.
            db.ChangeTracker.Clear();
            return false;
        }
    }

    /// <inheritdoc />
    public async ValueTask<bool> TryDeleteUserAsync(
        UserId userId, int passwordVersion, CancellationToken cancellationToken = default) =>
        await db.Users
            .Where(user => user.Id == userId && user.PasswordVersion == passwordVersion)
            .ExecuteDeleteAsync(cancellationToken) == 1;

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

    /// <inheritdoc />
    public async ValueTask<bool> TryChangeTimeZoneAsync(
        UserId userId,
        string timeZoneId,
        TimeZoneInfo timeZone,
        DateTime nowUtc,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(timeZone);
        DateTime now = DateTime.SpecifyKind(nowUtc, DateTimeKind.Utc);

        // READ COMMITTED and the same order of locks as for new and changed subscriptions: first the user, then the
        // subscriptions. Changes that were waiting for the lock are planned again below, and later ones read the new time
        // zone. Only a subscription that is created at the same moment may keep the old time zone until it is sent once.
        await using IDbContextTransaction transaction = await db.Database
            .BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken);

        User? user = await db.Users
            .FromSql($"SELECT * FROM users WHERE Id = {userId.Value} FOR UPDATE")
            .SingleOrDefaultAsync(cancellationToken);
        if (user is null)
            return false;

        user.ChangeTimeZone(timeZoneId);

        List<NewsletterSubscription> subscriptions = await db.NewsletterSubscriptions
            .FromSql($"SELECT * FROM news WHERE UserId = {userId.Value} FOR UPDATE")
            .ToListAsync(cancellationToken);
        foreach (NewsletterSubscription subscription in subscriptions)
        {
            // A due newsletter stays planned, so the worker still sends it. Paused ones without a plan get one when they are
            // turned on.
            bool isPlanned = subscription.NextDigestSlotUtc is not null || subscription.IsEnabled;
            if (!isPlanned || subscription.NextDigestSlotUtc <= now
                || subscription.SendOnWeekdays.Count == 0 || subscription.SendAtTimes.Count == 0)
            {
                continue;
            }

            subscription.SetNextDigestSlot(NewsletterNextRunCalculator.ComputeNextOccurrenceUtcAfter(
                subscription.SendOnWeekdays, subscription.SendAtTimes, timeZone, now));
        }

        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return true;
    }

    private static UserScopeDto MapToUserScope(User user) => new()
    {
        UserId = user.Id.Value,
        Name = user.Name,
        Email = user.Email.Value,
        IsEmailVerified = user.IsEmailVerified,
        TimeZoneId = user.TimeZoneId,
    };
}

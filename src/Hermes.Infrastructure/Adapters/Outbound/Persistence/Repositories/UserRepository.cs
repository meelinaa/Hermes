using System.Data;
using Hermes.Application.DTOs.User;
using Hermes.Domain.Entities;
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
public sealed class UserRepository(HermesDbContext db) : IUserRepository
{
    /// <inheritdoc />
    public async ValueTask SetUserAsync(User user, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(user);
        if (user.Id.Value != 0)
            throw new ArgumentException("New users must have id 0 before insert.", nameof(user));

        bool exists = await db.Users.AsNoTracking()
            .AnyAsync(userEntity => userEntity.Email == user.Email, cancellationToken)
            .ConfigureAwait(false);
        if (exists)
            throw new EmailAlreadyExistsException();

        await db.Users.AddAsync(user, cancellationToken).ConfigureAwait(false);
        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async ValueTask<UserScopeDto?> GetUserByNameAsync(string name, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(name))
            throw new ArgumentException("Name cannot be empty.", nameof(name));

        User? user = await db.Users.AsNoTracking()
            .FirstOrDefaultAsync(userEntity => userEntity.Name == name, cancellationToken)
            .ConfigureAwait(false);

        return user is null ? null : MapToUserScope(user);
    }

    /// <inheritdoc />
    public async ValueTask<UserScopeDto?> GetUserByEmailAsync(string email, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(email))
            throw new ArgumentException("Email cannot be empty.", nameof(email));

        EmailAddress normalized = EmailAddress.Parse(email);
        User? user = await db.Users.AsNoTracking()
            .FirstOrDefaultAsync(userEntity => userEntity.Email == normalized, cancellationToken)
            .ConfigureAwait(false);

        return user is null ? null : MapToUserScope(user);
    }

    /// <inheritdoc />
    public async ValueTask<UserScopeDto?> GetUserByIdAsync(UserId id, CancellationToken cancellationToken = default)
    {
        if (id.Value <= 0)
            throw new ArgumentOutOfRangeException(nameof(id), id.Value, "User id must be greater than zero.");

        User? user = await db.Users.AsNoTracking()
            .FirstOrDefaultAsync(userEntity => userEntity.Id == id, cancellationToken)
            .ConfigureAwait(false);
        return user is null ? null : MapToUserScope(user);
    }

    /// <inheritdoc />
    public async ValueTask<User?> GetUserEntityForAuthenticationByNameAsync(string name, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(name))
            return null;
        User? user = await db.Users.AsNoTracking()
            .FirstOrDefaultAsync(userEntity => userEntity.Name == name, cancellationToken)
            .ConfigureAwait(false);
        return user;
    }

    /// <inheritdoc />
    public async ValueTask<User?> GetUserEntityForAuthenticationByEmailAsync(string email, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(email))
            return null;

        EmailAddress normalized = EmailAddress.Parse(email);

        User? user = await db.Users.AsNoTracking()
            .FirstOrDefaultAsync(userEntity => userEntity.Email == normalized, cancellationToken)
            .ConfigureAwait(false);

        return user;
    }

    /// <inheritdoc />
    public async ValueTask<User?> GetUserEntityForAuthenticationByIdAsync(UserId id, CancellationToken cancellationToken = default)
    {
        if (id.Value <= 0)
            throw new ArgumentOutOfRangeException(nameof(id), id.Value, "User id must be greater than zero.");

        User? user = await db.Users
            .AsNoTracking()
            .FirstOrDefaultAsync(userEntity => userEntity.Id == id, cancellationToken)
            .ConfigureAwait(false);
        return user;
    }

    /// <inheritdoc />
    public async ValueTask<User?> GetUserEntityByIdAsync(UserId id, CancellationToken cancellationToken = default)
    {
        if (id.Value <= 0)
            return null;
        return await db.Users.AsNoTracking()
            .FirstOrDefaultAsync(userEntity => userEntity.Id == id, cancellationToken)
            .ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async ValueTask UpdateUserAsync(User user, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(user);
        if (user.Id.Value <= 0)
            throw new ArgumentException("User id must be greater than zero for update.", nameof(user));

        User? entity = await db.Users.FirstOrDefaultAsync(userEntity => userEntity.Id == user.Id, cancellationToken).ConfigureAwait(false);
        if (entity is null)
            throw new UserNotFoundException($"User with id {user.Id} was not found.");

        entity.Rename(user.Name);
        if (entity.ChangePrimaryEmail(user.Email))
        {
            // EF only writes columns that differ from the loaded values. If a parallel request verifies the old address
            // between load and save, "unverified" looks unchanged here and the new address would end up verified.
            // So the reset is always written in the same statement as the new address.
            EntityEntry<User> entry = db.Entry(entity);
            entry.Property(userEntity => userEntity.IsEmailVerified).IsModified = true;
            entry.Property(userEntity => userEntity.TwoFactorCode).IsModified = true;
            entry.Property(userEntity => userEntity.TwoFactorExpiry).IsModified = true;
            entry.Property(userEntity => userEntity.VerificationFailedAttempts).IsModified = true;
        }

        if (!string.IsNullOrWhiteSpace(user.PasswordHash))
            entity.ReplacePasswordHash(user.PasswordHash);

        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async ValueTask DeleteUserAsync(UserScopeDto user, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(user);
        if (user.UserId <= 0)
            throw new ArgumentException("User id must be greater than zero.", nameof(user));

        bool exists = await db.Users.AsNoTracking()
            .AnyAsync(userEntity => userEntity.Id == new UserId(user.UserId), cancellationToken)
            .ConfigureAwait(false);
        if (!exists)
            throw new UserNotFoundException($"User with id {user.UserId} was not found.");

        await db.Users.Where(u => u.Id == new UserId(user.UserId)).ExecuteDeleteAsync(cancellationToken).ConfigureAwait(false);
    }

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

        // READ COMMITTED: after waiting for the lock, the limit check must include mails that were recorded in the meantime.
        await using IDbContextTransaction transaction = await db.Database
            .BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken)
            .ConfigureAwait(false);

        // Locks the user's row until the transaction ends, so reservations for the same user run one after another.
        // This also covers the address: only one user can have it at a time, and it cannot change while the row is locked.
        List<string> lockedEmails = await db.Database
            .SqlQuery<string>($"SELECT Email FROM users WHERE Id = {userId.Value} FOR UPDATE")
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        // Compared here and not in SQL: the column's collation treats some different addresses as equal, e.g. "ss" and "ß".
        if (lockedEmails.Count == 0 || EmailAddress.Parse(lockedEmails[0]) != recipient)
            return VerificationMailReservation.AddressChanged();

        TimeSpan? waitTime = await GetVerificationMailWaitTimeAsync(userId, recipient, nowUtc, cancellationToken).ConfigureAwait(false);
        if (waitTime is { } retryAfter)
            return VerificationMailReservation.LimitReached(retryAfter);

        VerificationMail mail = VerificationMail.Create(userId, recipient, nowUtc);
        await db.VerificationMails.AddAsync(mail, cancellationToken).ConfigureAwait(false);
        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);

        // Same effect as User.EnableTwoFactor.
        await db.Users
            .Where(userEntity => userEntity.Id == userId)
            .ExecuteUpdateAsync(setters => setters
                .SetProperty(userEntity => userEntity.TwoFactorCode, code)
                .SetProperty(userEntity => userEntity.TwoFactorExpiry, expires)
                .SetProperty(userEntity => userEntity.VerificationFailedAttempts, 0),
                cancellationToken)
            .ConfigureAwait(false);

        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        return VerificationMailReservation.Reserved(mail.Id);
    }

    /// <inheritdoc />
    public async ValueTask ReleaseVerificationMailAsync(long mailId, CancellationToken cancellationToken = default) =>
        await db.VerificationMails
            .Where(mail => mail.Id == mailId)
            .ExecuteDeleteAsync(cancellationToken)
            .ConfigureAwait(false);

    /// <inheritdoc />
    public async ValueTask<TimeSpan?> GetVerificationMailWaitTimeAsync(
        UserId userId,
        EmailAddress recipient,
        DateTime nowUtc,
        CancellationToken cancellationToken = default)
    {
        DateTime windowStartUtc = nowUtc - VerificationMailLimit.Window;
        string recipientHash = VerificationMail.HashRecipient(recipient);

        // Two queries, so each one can use its own index.
        List<DateTime> sentByUser = await db.VerificationMails
            .Where(mail => mail.UserId == userId && mail.SentAtUtc > windowStartUtc)
            .Select(mail => mail.SentAtUtc)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        List<DateTime> sentToRecipient = await db.VerificationMails
            .Where(mail => mail.RecipientHash == recipientHash && mail.SentAtUtc > windowStartUtc)
            .Select(mail => mail.SentAtUtc)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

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
            .ExecuteDeleteAsync(cancellationToken)
            .ConfigureAwait(false);

    /// <inheritdoc />
    public async ValueTask<bool> TryCompleteUserEmailVerificationAsync(
        UserId userId,
        string checkedVerificationCode,
        CancellationToken cancellationToken = default)
    {
        if (userId.Value <= 0)
            throw new ArgumentOutOfRangeException(nameof(userId), userId.Value, "User id must be greater than zero.");
        ArgumentException.ThrowIfNullOrWhiteSpace(checkedVerificationCode);

        if (!db.Database.IsRelational())
        {
            User? user = await db.Users
                .FirstOrDefaultAsync(
                    userEntity => userEntity.Id == userId && userEntity.TwoFactorCode == checkedVerificationCode,
                    cancellationToken)
                .ConfigureAwait(false);
            if (user is null)
                return false;

            user.VerifyEmail();
            user.DisableTwoFactor();
            await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
            return true;
        }

        // Same effect as User.VerifyEmail and User.DisableTwoFactor, but only while the checked code is still stored.
        int updated = await db.Users
            .Where(userEntity => userEntity.Id == userId && userEntity.TwoFactorCode == checkedVerificationCode)
            .ExecuteUpdateAsync(setters => setters
                .SetProperty(userEntity => userEntity.IsEmailVerified, true)
                .SetProperty(userEntity => userEntity.TwoFactorCode, (string?)null)
                .SetProperty(userEntity => userEntity.TwoFactorExpiry, (DateTime?)null)
                .SetProperty(userEntity => userEntity.VerificationFailedAttempts, 0),
                cancellationToken)
            .ConfigureAwait(false);
        return updated == 1;
    }

    /// <inheritdoc />
    public async ValueTask<bool> TryConsumeVerificationAttemptAsync(UserId userId, int maxAttempts, CancellationToken cancellationToken = default)
    {
        if (userId.Value <= 0)
            throw new ArgumentOutOfRangeException(nameof(userId), userId.Value, "User id must be greater than zero.");
        ArgumentOutOfRangeException.ThrowIfLessThan(maxAttempts, 1);

        if (db.Database.ProviderName == "Microsoft.EntityFrameworkCore.InMemory")
        {
            User? user = await db.Users
                .FirstOrDefaultAsync(u => u.Id == userId && u.VerificationFailedAttempts < maxAttempts, cancellationToken)
                .ConfigureAwait(false);
            if (user is null || !user.TryRegisterVerificationAttempt())
                return false;

            await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
            return true;
        }

        // Conditional increment: concurrent requests cannot both pass the limit check.
        int updated = await db.Users
            .Where(u => u.Id == userId && u.TwoFactorCode != null && u.VerificationFailedAttempts < maxAttempts)
            .ExecuteUpdateAsync(setters => setters.SetProperty(u => u.VerificationFailedAttempts, u => u.VerificationFailedAttempts + 1), cancellationToken)
            .ConfigureAwait(false);
        return updated == 1;
    }

    private static UserScopeDto MapToUserScope(User user) => new()
    {
        UserId = user.Id.Value,
        Name = user.Name,
        Email = user.Email.Value,
        IsEmailVerified = user.IsEmailVerified
    };
}

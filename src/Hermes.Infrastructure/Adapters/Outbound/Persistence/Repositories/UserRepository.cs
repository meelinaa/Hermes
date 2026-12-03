using Hermes.Application.DTOs.User;
using Hermes.Domain.Entities;
using Hermes.Domain.Exceptions;
using Hermes.Infrastructure.Adapters.Outbound.Persistence.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using EmailAddress = Hermes.Domain.ValueObjects.Email;
using Hermes.Domain.ValueObjects;
using Hermes.Application.Ports.Outbound.Persistence;

namespace Hermes.Infrastructure.Adapters.Outbound.Persistence.Repositories;

/// <summary>
/// Stores users and their profiles. Signing in, mails with codes and links, and time zones have their own classes.
/// </summary>
internal sealed class UserRepository(HermesDbContext db) : IUserStore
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

    private static UserScopeDto MapToUserScope(User user) => new()
    {
        UserId = user.Id.Value,
        Name = user.Name,
        Email = user.Email.Value,
        IsEmailVerified = user.IsEmailVerified,
        TimeZoneId = user.TimeZoneId,
    };
}

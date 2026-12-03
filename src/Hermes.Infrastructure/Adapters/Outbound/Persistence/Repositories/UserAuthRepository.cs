using Hermes.Domain.Entities;
using Hermes.Domain.Exceptions;
using Hermes.Infrastructure.Adapters.Outbound.Persistence.Data;
using Microsoft.EntityFrameworkCore;
using EmailAddress = Hermes.Domain.ValueObjects.Email;
using Hermes.Domain.ValueObjects;
using Hermes.Application.Ports.Outbound.Persistence;

namespace Hermes.Infrastructure.Adapters.Outbound.Persistence.Repositories;

/// <summary>
/// Reads users for signing in and replaces old password hashes.
/// </summary>
internal sealed class UserAuthRepository(HermesDbContext db) : IUserAuthStore
{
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
}

using FluentResults;
using Hermes.Application.DTOs.User;
using Hermes.Application.Errors;
using Hermes.Application.Ports.Inbound;
using Hermes.Domain.ValueObjects;
using Hermes.Application.Ports.Outbound.Persistence;

namespace Hermes.Application.Services.Users;

/// <summary>
/// Service implementation for querying user profiles.
/// Follows Interface Segregation by depending strictly on <see cref="IUserStore"/>.
/// </summary>
public sealed class UserService(IUserStore db) : IUserService
{
    /// <summary>
    /// Looks up a user account by its unique identifier.
    /// </summary>
    /// <param name="id">The unique user identifier.</param>
    /// <param name="cancellationToken">A token to observe while waiting for the async operation to complete.</param>
    /// <returns>A Result containing the user scope DTO or a not-found error.</returns>
    public async ValueTask<Result<UserScopeDto>> GetUserByIdAsync(UserId id, CancellationToken cancellationToken = default)
    {
        if (id.Value <= 0)
            return Result.Fail(new ValidationError("Id must be greater than zero."));
            
        UserScopeDto? user = await db.GetUserByIdAsync(id, cancellationToken).ConfigureAwait(false);
        if (user is null)
            return Result.Fail(new UserNotFoundError(id.Value));
            
        return Result.Ok(user);
    }

    /// <summary>
    /// Looks up a user account by its email address.
    /// </summary>
    /// <param name="email">The email address to search for.</param>
    /// <param name="cancellationToken">A token to observe while waiting for the async operation to complete.</param>
    /// <returns>A Result containing the user scope DTO or a not-found error.</returns>
    public async ValueTask<Result<UserScopeDto>> GetUserByEmailAsync(string email, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(email))
            return Result.Fail(new ValidationError("Email cannot be null or whitespace."));
            
        UserScopeDto? user = await db.GetUserByEmailAsync(email, cancellationToken).ConfigureAwait(false);
        if (user is null)
            return Result.Fail(new UserNotFoundError(email, isEmail: true));
            
        return Result.Ok(user);
    }
}

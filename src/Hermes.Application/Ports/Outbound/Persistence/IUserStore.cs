using Hermes.Application.DTOs.User;
using Hermes.Domain.Entities;
using Hermes.Domain.ValueObjects;

namespace Hermes.Application.Ports.Outbound.Persistence;

/// <summary>
/// Outbound port for user profile CRUD, retrieval, and identity entity persistence.
/// </summary>
public interface IUserStore
{
    /// <summary>
    /// Inserts a newly created user into the persistence store.
    /// </summary>
    /// <param name="user">The user entity to persist.</param>
    /// <param name="cancellationToken">A token to observe while waiting for the async operation to complete.</param>
    /// <returns>A ValueTask representing the asynchronous operation.</returns>
    ValueTask SetUserAsync(User user, CancellationToken cancellationToken = default);

    /// <summary>
    /// Retrieves user scope information matching the specified email address.
    /// </summary>
    /// <param name="email">The email address to search for.</param>
    /// <param name="cancellationToken">A token to observe while waiting for the async operation to complete.</param>
    /// <returns>The matching user scope DTO, or null if not found.</returns>
    ValueTask<UserScopeDto?> GetUserByEmailAsync(string email, CancellationToken cancellationToken = default);

    /// <summary>
    /// Retrieves user scope information matching the specified unique user ID.
    /// </summary>
    /// <param name="id">The user ID to search for.</param>
    /// <param name="cancellationToken">A token to observe while waiting for the async operation to complete.</param>
    /// <returns>The matching user scope DTO, or null if not found.</returns>
    ValueTask<UserScopeDto?> GetUserByIdAsync(UserId id, CancellationToken cancellationToken = default);

    /// <summary>
    /// Retrieves the user entity by ID. To change it, use <see cref="GetUserForUpdateAsync"/>.
    /// </summary>
    /// <param name="id">The user ID to search for.</param>
    /// <param name="cancellationToken">A token to observe while waiting for the async operation to complete.</param>
    /// <returns>The matching user domain entity, or null if not found.</returns>
    ValueTask<User?> GetUserEntityByIdAsync(UserId id, CancellationToken cancellationToken = default);

    /// <summary>
    /// Changes only the name. This needs no password, so nothing else may change.
    /// </summary>
    /// <param name="userId">The user.</param>
    /// <param name="name">The new name.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>A task that completes when the name has been saved.</returns>
    ValueTask RenameUserAsync(UserId userId, string name, CancellationToken cancellationToken = default);

    /// <summary>
    /// Loads a user to change and then save it with <see cref="TryUpdateUserAsync"/>. First, check whether the changes are
    /// allowed, because they could otherwise be saved together with something else.
    /// </summary>
    /// <param name="userId">The user.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>The user, or <see langword="null"/> if there is none.</returns>
    ValueTask<User?> GetUserForUpdateAsync(UserId userId, CancellationToken cancellationToken = default);

    /// <summary>
    /// Saves everything that has changed since the user was loaded with <see cref="GetUserForUpdateAsync"/>. Everything else
    /// stays as it is in the database.
    /// </summary>
    /// <param name="user">The changed user.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>
    /// <see langword="false"/> if the user has been deleted or has a new password in the meantime. Nothing is saved then,
    /// because the password that allowed the changes is not valid any more.
    /// </returns>
    ValueTask<bool> TryUpdateUserAsync(User user, CancellationToken cancellationToken = default);

    /// <summary>
    /// Deletes a user and everything that belongs to them, e.g. newsletters and sessions.
    /// </summary>
    /// <param name="userId">The user to delete.</param>
    /// <param name="passwordVersion">The version of the password that was checked.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>
    /// <see langword="false"/> if the user has been deleted or has a new password in the meantime. Nothing is deleted then.
    /// </returns>
    ValueTask<bool> TryDeleteUserAsync(UserId userId, int passwordVersion, CancellationToken cancellationToken = default);
}

using Hermes.Domain.Entities;
using Hermes.Domain.ValueObjects;

namespace Hermes.Application.Ports.Outbound.Persistence;

/// <summary>
/// Outbound port for credential lookups and security evaluation during user authentication.
/// </summary>
public interface IUserAuthStore
{
    /// <summary>
    /// Retrieves the complete user domain entity by email address including hashed credentials for authentication verification.
    /// </summary>
    /// <param name="email">The email address to look up.</param>
    /// <param name="cancellationToken">A token to observe while waiting for the async operation to complete.</param>
    /// <returns>The matching user entity with hashed credentials, or null if not found.</returns>
    ValueTask<User?> GetUserEntityForAuthenticationByEmailAsync(string email, CancellationToken cancellationToken = default);

    /// <summary>
    /// Retrieves the complete user domain entity by ID including hashed credentials for authentication and token validation.
    /// </summary>
    /// <param name="id">The unique user ID.</param>
    /// <param name="cancellationToken">A token to observe while waiting for the async operation to complete.</param>
    /// <returns>The matching user entity with hashed credentials, or null if not found.</returns>
    ValueTask<User?> GetUserEntityForAuthenticationByIdAsync(UserId id, CancellationToken cancellationToken = default);

    /// <summary>
    /// Replaces a hash with a more secure one of the same password. This is not a new password, so all sessions stay valid.
    /// Does nothing if the user has another hash in the meantime.
    /// </summary>
    /// <param name="userId">The user.</param>
    /// <param name="oldHash">The hash to replace.</param>
    /// <param name="newHash">The new hash of the same password.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>A task that completes when the hash has been replaced.</returns>
    ValueTask ReplacePasswordHashAsync(
        UserId userId, string oldHash, string newHash, CancellationToken cancellationToken = default);
}

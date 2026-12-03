using Hermes.Domain.ValueObjects;

namespace Hermes.Application.Ports.Outbound.Security;

/// <summary>
/// Outbound port for hashing the secrets in links for a new password. Only their hashes are stored, so somebody who can read
/// the database cannot set a new password.
/// </summary>
public interface IPasswordResetTokenHasher
{
    /// <summary>
    /// Hashes a secret with its own key, which differs from the key of verification codes.
    /// </summary>
    /// <param name="userId">The user who gets the link. The same secret has another hash for other users.</param>
    /// <param name="token">The secret from the link.</param>
    /// <returns>The hash, with 64 characters.</returns>
    string Hash(UserId userId, string token);
}

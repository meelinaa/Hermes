using Hermes.Domain.ValueObjects;

namespace Hermes.Application.Ports.Outbound.Security;

/// <summary>
/// Encrypts the secrets of authenticator apps for the database. A secret only works for the user it was encrypted for, so it
/// cannot be copied to another account.
/// </summary>
public interface IAuthenticatorSecretProtector
{
    /// <summary>
    /// Encrypts a secret.
    /// </summary>
    /// <param name="userId">The user who owns the secret.</param>
    /// <param name="secret">The secret.</param>
    /// <returns>Text for the database.</returns>
    string Protect(UserId userId, ReadOnlySpan<byte> secret);

    /// <summary>
    /// Decrypts a secret.
    /// </summary>
    /// <param name="userId">The user who owns the secret.</param>
    /// <param name="protectedSecret">The text from the database.</param>
    /// <param name="secret">The secret, if it could be decrypted.</param>
    /// <returns>
    /// Whether it worked. It does not if the text was changed, belongs to another user, or was encrypted with another key.
    /// </returns>
    bool TryUnprotect(UserId userId, string protectedSecret, out byte[] secret);
}

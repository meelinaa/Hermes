namespace Hermes.Application.Ports.Outbound.Security;

/// <summary>
/// Outbound port for cryptographic password hashing and verification,
/// decoupling the application core from specific hashing libraries and algorithms (e.g. BCrypt, Argon2).
/// </summary>
public interface IPasswordHasher
{
    /// <summary>
    /// Computes a cryptographically secure hash of the provided plain text password.
    /// </summary>
    /// <param name="password">The plain text password to hash.</param>
    /// <returns>A salted and hashed password string.</returns>
    string HashPassword(string password);

    /// <summary>
    /// Verifies whether the provided plain text password matches the stored cryptographic hash. Rejecting a password always
    /// takes as long as <see cref="HashPassword"/>, even for older hashes. Otherwise, the time would reveal which addresses
    /// have an account, because signing in with an unknown address also hashes the password.
    /// </summary>
    /// <param name="password">The plain text password to verify.</param>
    /// <param name="passwordHash">The stored hash to compare against.</param>
    /// <returns>True if the password matches the hash; otherwise false.</returns>
    bool VerifyPassword(string password, string passwordHash);

    /// <summary>
    /// Returns whether the hash is older and less secure than new ones. It should be replaced as soon as the user signs in,
    /// because this needs the password.
    /// </summary>
    /// <param name="passwordHash">The stored hash.</param>
    /// <returns>Whether the hash should be replaced.</returns>
    bool NeedsRehash(string passwordHash);
}

using Hermes.Domain.ValueObjects;

namespace Hermes.Application.Ports.Outbound.Security;

/// <summary>
/// Outbound port for hashing verification codes. Only their hashes are stored.
/// </summary>
public interface IVerificationCodeHasher
{
    /// <summary>
    /// Hashes a code with a secret key. Without it, anybody who can read the database could find out the code, because
    /// there are only 1,000,000 of them (L21).
    /// </summary>
    /// <param name="userId">The user who gets the code. The same code has another hash for other users.</param>
    /// <param name="code">The six digits of the code.</param>
    /// <returns>The hash, with 64 characters.</returns>
    string Hash(UserId userId, string code);
}

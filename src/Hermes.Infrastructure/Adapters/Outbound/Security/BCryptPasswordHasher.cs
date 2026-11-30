using System.Globalization;
using Hermes.Application.Ports.Outbound.Security;

namespace Hermes.Infrastructure.Adapters.Outbound.Security;

/// <summary>
/// Hashes passwords with BCrypt. It is slow on purpose, so guessing passwords takes very long if somebody steals the hashes.
/// </summary>
/// <param name="workFactor">Each step doubles the time for a new hash. Tests use a lower one to be faster.</param>
public sealed class BCryptPasswordHasher(int workFactor = BCryptPasswordHasher.WORK_FACTOR) : IPasswordHasher
{
    /// <summary>
    /// The work factor for new hashes. OWASP recommends at least 10 and as much as the server can handle, while a hash takes
    /// less than one second.
    /// </summary>
    public const int WORK_FACTOR = 12;

    /// <inheritdoc />
    public string HashPassword(string password)
    {
        ArgumentNullException.ThrowIfNull(password);
        return BCrypt.Net.BCrypt.HashPassword(password, workFactor);
    }

    /// <inheritdoc />
    public bool VerifyPassword(string password, string passwordHash)
    {
        if (string.IsNullOrEmpty(password) || string.IsNullOrEmpty(passwordHash))
            return false;

        if (BCrypt.Net.BCrypt.Verify(password, passwordHash))
            return true;

        // Older hashes can be checked faster. Each additional hash takes as long as everything before it.
        int hashWorkFactor = int.Parse(
            BCrypt.Net.BCrypt.InterrogateHash(passwordHash).WorkFactor, CultureInfo.InvariantCulture);
        for (int factor = hashWorkFactor; factor < workFactor; factor++)
            BCrypt.Net.BCrypt.HashPassword(password, factor);

        return false;
    }

    /// <inheritdoc />
    public bool NeedsRehash(string passwordHash) => BCrypt.Net.BCrypt.PasswordNeedsRehash(passwordHash, workFactor);
}

using System.Security.Cryptography;
using System.Text;
using Hermes.Application.Options.Newsletter;
using Hermes.Application.Ports.Outbound.Security;
using Hermes.Domain.ValueObjects;
using Microsoft.Extensions.Options;

namespace Hermes.Infrastructure.Adapters.Outbound.Security;

/// <summary>
/// Hashes the secrets of links for a new password with HMAC-SHA256. The worker creates the hash and the API checks it, so they
/// need the same key, like for verification codes.
/// </summary>
public sealed class HmacPasswordResetTokenHasher(IOptions<UnsubscribeOptions> options) : IPasswordResetTokenHasher
{
    /// <inheritdoc />
    public string Hash(UserId userId, string token)
    {
        ArgumentNullException.ThrowIfNull(token);

        // A key of its own, so these hashes cannot be used as verification codes or signatures, or the other way round.
        byte[] key = HKDF.DeriveKey(
            HashAlgorithmName.SHA256,
            Encoding.UTF8.GetBytes(options.Value.SigningKey),
            HMACSHA256.HashSizeInBytes,
            info: "Hermes password reset links"u8.ToArray());

        return Convert.ToHexString(HMACSHA256.HashData(key, Encoding.UTF8.GetBytes($"{userId.Value}:{token}")));
    }
}

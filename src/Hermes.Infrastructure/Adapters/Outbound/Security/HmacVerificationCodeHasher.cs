using System.Security.Cryptography;
using System.Text;
using Hermes.Application.Options.Newsletter;
using Hermes.Application.Ports.Outbound.Security;
using Hermes.Domain.ValueObjects;
using Microsoft.Extensions.Options;

namespace Hermes.Infrastructure.Adapters.Outbound.Security;

/// <summary>
/// Hashes verification codes with HMAC-SHA256. The worker creates the hash and the API checks it, so they need the same key.
/// They already share the key for unsubscribe links.
/// </summary>
public sealed class HmacVerificationCodeHasher(IOptions<UnsubscribeOptions> options) : IVerificationCodeHasher
{
    /// <inheritdoc />
    public string Hash(UserId userId, string code)
    {
        // A separate key, so these hashes cannot be used as signatures of unsubscribe links, or the other way round.
        byte[] key = HKDF.DeriveKey(
            HashAlgorithmName.SHA256,
            Encoding.UTF8.GetBytes(options.Value.SigningKey),
            HMACSHA256.HashSizeInBytes,
            info: "Hermes verification codes"u8.ToArray());

        return Convert.ToHexString(HMACSHA256.HashData(key, Encoding.UTF8.GetBytes($"{userId.Value}:{code}")));
    }
}

using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using Hermes.Application.Options.Newsletter;
using Hermes.Application.Ports.Outbound.Security;
using Hermes.Domain.ValueObjects;
using Microsoft.Extensions.Options;

namespace Hermes.Infrastructure.Adapters.Outbound.Security;

/// <summary>
/// Encrypts the secrets of authenticator apps with AES-256-GCM. The key comes from <c>Unsubscribe:SigningKey</c>, like the
/// keys for verification codes, but is a different one (HKDF). The ID of the user is authenticated as well, so a secret does
/// not work in another account.
/// </summary>
/// <remarks>
/// If <c>Unsubscribe:SigningKey</c> changes, the secrets cannot be decrypted any more. Users then sign in with a recovery
/// code and set up the app again (see <see cref="Hermes.Domain.Services.RecoveryCodes"/>).
/// </remarks>
public sealed class AesGcmAuthenticatorSecretProtector(IOptions<UnsubscribeOptions> options) : IAuthenticatorSecretProtector
{
    /// <summary>The first byte of each text, so a later format can be told apart.</summary>
    private const byte FORMAT_VERSION = 1;

    private const int KEY_BYTES = 32;

    /// <inheritdoc />
    public string Protect(UserId userId, ReadOnlySpan<byte> secret)
    {
        byte[] result = new byte[1 + AesGcm.NonceByteSizes.MaxSize + AesGcm.TagByteSizes.MaxSize + secret.Length];
        result[0] = FORMAT_VERSION;
        Span<byte> nonce = result.AsSpan(1, AesGcm.NonceByteSizes.MaxSize);
        Span<byte> tag = result.AsSpan(1 + nonce.Length, AesGcm.TagByteSizes.MaxSize);
        Span<byte> cipherText = result.AsSpan(1 + nonce.Length + tag.Length);
        RandomNumberGenerator.Fill(nonce);

        using AesGcm aes = new(DeriveKey(), AesGcm.TagByteSizes.MaxSize);
        aes.Encrypt(nonce, secret, cipherText, tag, AssociatedData(userId));
        return Convert.ToBase64String(result);
    }

    /// <inheritdoc />
    public bool TryUnprotect(UserId userId, string protectedSecret, out byte[] secret)
    {
        secret = [];
        byte[] data;
        try
        {
            data = Convert.FromBase64String(protectedSecret);
        }
        catch (FormatException)
        {
            return false;
        }

        int headerLength = 1 + AesGcm.NonceByteSizes.MaxSize + AesGcm.TagByteSizes.MaxSize;
        if (data.Length <= headerLength || data[0] != FORMAT_VERSION)
            return false;

        byte[] plainText = new byte[data.Length - headerLength];
        using AesGcm aes = new(DeriveKey(), AesGcm.TagByteSizes.MaxSize);
        try
        {
            aes.Decrypt(
                data.AsSpan(1, AesGcm.NonceByteSizes.MaxSize),
                data.AsSpan(headerLength),
                data.AsSpan(1 + AesGcm.NonceByteSizes.MaxSize, AesGcm.TagByteSizes.MaxSize),
                plainText,
                AssociatedData(userId));
        }
        catch (AuthenticationTagMismatchException)
        {
            return false;
        }

        secret = plainText;
        return true;
    }

    private byte[] DeriveKey() => HKDF.DeriveKey(
        HashAlgorithmName.SHA256,
        Encoding.UTF8.GetBytes(options.Value.SigningKey),
        KEY_BYTES,
        info: "Hermes authenticator secrets"u8.ToArray());

    private static byte[] AssociatedData(UserId userId)
    {
        byte[] data = new byte[sizeof(int)];
        BinaryPrimitives.WriteInt32BigEndian(data, userId.Value);
        return data;
    }
}

using System.Buffers;
using System.Buffers.Binary;
using System.Buffers.Text;
using System.Security.Cryptography;
using System.Text;
using Hermes.Application.Options.Newsletter;
using Hermes.Application.Ports.Outbound.Security;
using Hermes.Domain.ValueObjects;
using Microsoft.Extensions.Options;

namespace Hermes.Infrastructure.Adapters.Outbound.Security;

/// <summary>
/// Creates and validates unsubscribe tokens with HMAC-SHA256. Tokens are not stored anywhere.
/// Layout before Base64Url encoding: version (1 byte), user ID (4 bytes), newsletter ID (4 bytes), signature (32 bytes).
/// The fixed length leaves no room for ambiguous parsing.
/// </summary>
public sealed class HmacUnsubscribeTokenProvider(IOptions<UnsubscribeOptions> options) : IUnsubscribeTokenProvider
{
    private const byte TOKEN_VERSION = 1;
    private const int USER_ID_OFFSET = 1;
    private const int NEWSLETTER_ID_OFFSET = USER_ID_OFFSET + sizeof(int);
    private const int PAYLOAD_LENGTH = NEWSLETTER_ID_OFFSET + sizeof(int);
    private const int TOKEN_LENGTH = PAYLOAD_LENGTH + HMACSHA256.HashSizeInBytes;

    /// <inheritdoc />
    public string CreateToken(UserId userId, NewsletterId newsletterId)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(userId.Value, nameof(userId));
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(newsletterId.Value, nameof(newsletterId));

        Span<byte> tokenBytes = stackalloc byte[TOKEN_LENGTH];
        tokenBytes[0] = TOKEN_VERSION;
        BinaryPrimitives.WriteInt32BigEndian(tokenBytes[USER_ID_OFFSET..], userId.Value);
        BinaryPrimitives.WriteInt32BigEndian(tokenBytes[NEWSLETTER_ID_OFFSET..], newsletterId.Value);
        Sign(tokenBytes[..PAYLOAD_LENGTH], tokenBytes[PAYLOAD_LENGTH..]);

        return Base64Url.EncodeToString(tokenBytes);
    }

    /// <inheritdoc />
    public bool TryReadToken(string? token, out UserId userId, out NewsletterId newsletterId)
    {
        userId = default;
        newsletterId = default;

        if (token is null || token.Length != Base64Url.GetEncodedLength(TOKEN_LENGTH))
            return false;

        Span<byte> tokenBytes = stackalloc byte[TOKEN_LENGTH];
        OperationStatus status = Base64Url.DecodeFromChars(token, tokenBytes, out _, out int bytesWritten);
        if (status != OperationStatus.Done || bytesWritten != TOKEN_LENGTH)
            return false;

        Span<byte> expectedSignature = stackalloc byte[HMACSHA256.HashSizeInBytes];
        Sign(tokenBytes[..PAYLOAD_LENGTH], expectedSignature);
        if (!CryptographicOperations.FixedTimeEquals(tokenBytes[PAYLOAD_LENGTH..], expectedSignature))
            return false;

        // Only evaluated after the signature check, so the content is known to come from CreateToken.
        if (tokenBytes[0] != TOKEN_VERSION)
            return false;

        userId = new UserId(BinaryPrimitives.ReadInt32BigEndian(tokenBytes[USER_ID_OFFSET..]));
        newsletterId = new NewsletterId(BinaryPrimitives.ReadInt32BigEndian(tokenBytes[NEWSLETTER_ID_OFFSET..]));
        return true;
    }

    private void Sign(ReadOnlySpan<byte> payload, Span<byte> signature) =>
        HMACSHA256.HashData(Encoding.UTF8.GetBytes(options.Value.SigningKey), payload, signature);
}

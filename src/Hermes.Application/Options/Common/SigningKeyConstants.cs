namespace Hermes.Application.Options.Common;

/// <summary>
/// Rules for the keys that sign with HMAC-SHA256: <c>Jwt:SigningKey</c> and <c>Unsubscribe:SigningKey</c>.
/// </summary>
public static class SigningKeyConstants
{
    /// <summary>The minimum number of characters: 256 bits, as required for HS256.</summary>
    public const int MIN_LENGTH = 32;
}

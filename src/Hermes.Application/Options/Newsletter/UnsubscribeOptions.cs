using System.ComponentModel.DataAnnotations;

namespace Hermes.Application.Options.Newsletter;

/// <summary>
/// Configuration options for the signed unsubscribe links in newsletter mails. Their key also protects verification codes.
/// </summary>
public sealed class UnsubscribeOptions
{
    public const string SECTION_NAME = "Unsubscribe";

    public const int MIN_SIGNING_KEY_LENGTH = 32;

    /// <summary>
    /// Secret for signing unsubscribe links and for hashing verification codes (with a key that is derived from it). The
    /// worker signs and hashes, and the API validates, so both need the same value.
    /// Separate from <c>Jwt:SigningKey</c>: the worker must not be able to issue access tokens, and changing the JWT key
    /// must not break the links in mails that were already sent.
    /// </summary>
    [Required(ErrorMessage = "Unsubscribe:SigningKey is required. Use the same random value for the API and the worker.")]
    [MinLength(MIN_SIGNING_KEY_LENGTH, ErrorMessage = "Unsubscribe:SigningKey must be at least 32 characters long.")]
    public string SigningKey { get; set; } = null!;
}

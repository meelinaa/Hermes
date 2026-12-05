namespace Hermes.Application.Options.Newsletter;

/// <summary>
/// Configuration options for the signed unsubscribe links in newsletter mails. Their key also protects verification codes.
/// </summary>
public sealed class UnsubscribeOptions
{
    public const string SECTION_NAME = "Unsubscribe";


    /// <summary>
    /// Secret for signing unsubscribe links and for hashing verification codes (with a key that is derived from it). The
    /// worker signs and hashes, and the API validates, so both need the same value.
    /// Separate from <c>Jwt:SigningKey</c>: the worker must not be able to issue access tokens, and changing the JWT key
    /// must not break the links in mails that were already sent.
    /// </summary>
    [Required(ErrorMessage = "Unsubscribe:SigningKey is required. Use the same random value for the API and the worker.")]
    [MinLength(SigningKeyConstants.MIN_LENGTH, ErrorMessage = "Unsubscribe:SigningKey must be at least {1} characters long.")]
    public string SigningKey { get; set; } = null!;
}

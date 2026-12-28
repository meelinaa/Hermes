namespace Hermes.Application.Errors.Users;

/// <summary>
/// Error representing a request for another verification mail although too many were sent recently.
/// Maps to HTTP 429 Too Many Requests with a <c>Retry-After</c> header and custom Problem Type
/// (https://hermes.dev/problems/verification-mail-limit-reached).
/// </summary>
/// <remarks>
/// Initializes a new instance of the <see cref="VerificationMailLimitReachedError"/> class.
/// </remarks>
/// <param name="retryAfter">How long to wait until the next mail may be sent.</param>
public sealed class VerificationMailLimitReachedError(TimeSpan retryAfter) : DomainError("Too many verification emails were sent recently. Please try again later.")
{

    /// <summary>
    /// Gets how long to wait until the next mail may be sent.
    /// </summary>
    public TimeSpan RetryAfter { get; } = retryAfter;
}

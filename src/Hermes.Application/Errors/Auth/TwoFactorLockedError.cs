namespace Hermes.Application.Errors.Auth;

/// <summary>
/// Too many wrong codes in a row. Maps to HTTP 429 with custom Problem Type (https://hermes.dev/problems/two-factor-locked)
/// and a <c>Retry-After</c> header.
/// </summary>
/// <remarks>
/// Initializes a new instance of the <see cref="TwoFactorLockedError"/> class.
/// </remarks>
/// <param name="retryAfter">How long to wait until codes are checked again.</param>
public sealed class TwoFactorLockedError(TimeSpan retryAfter) : DomainError("Too many wrong codes. Please try again later.")
{

    /// <summary>How long to wait until codes are checked again.</summary>
    public TimeSpan RetryAfter { get; } = retryAfter;
}

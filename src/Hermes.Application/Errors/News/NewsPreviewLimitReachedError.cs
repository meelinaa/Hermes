namespace Hermes.Application.Errors.News;

/// <summary>
/// Error representing a live news search after the daily limit has been reached, either for the user or for all users.
/// Maps to HTTP 429 Too Many Requests with a <c>Retry-After</c> header and custom Problem Type
/// (https://hermes.dev/problems/news-preview-limit-reached).
/// </summary>
/// <remarks>
/// Initializes a new instance of the <see cref="NewsPreviewLimitReachedError"/> class.
/// </remarks>
/// <param name="retryAfter">How long to wait until the limit is reset.</param>
public sealed class NewsPreviewLimitReachedError(TimeSpan retryAfter) : DomainError("The daily limit for live news searches has been reached. Please try again later.")
{

    /// <summary>
    /// Gets how long to wait until the limit is reset.
    /// </summary>
    public TimeSpan RetryAfter { get; } = retryAfter;
}

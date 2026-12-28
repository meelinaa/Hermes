namespace Hermes.Application.Errors.News;

/// <summary>
/// Error representing a live news search that failed because the news API did not work or its key is missing. The log
/// contains the reason. Maps to HTTP 503 Service Unavailable with custom Problem Type
/// (https://hermes.dev/problems/news-search-unavailable).
/// </summary>
/// <remarks>
/// Initializes a new instance of the <see cref="NewsSearchUnavailableError"/> class.
/// </remarks>
public sealed class NewsSearchUnavailableError() : DomainError("Live news searches are currently unavailable. Please try again later.")
{
}

namespace Hermes.Application.Errors.News;

/// <summary>
/// Error representing a live news search or an active subscription that needs a keyword, because the news API cannot answer
/// it without one. Maps to HTTP 400 Bad Request with custom Problem Type
/// (https://hermes.dev/problems/news-keyword-required).
/// </summary>
/// <remarks>
/// Initializes a new instance of the <see cref="NewsKeywordRequiredError"/> class.
/// </remarks>
public sealed class NewsKeywordRequiredError() : DomainError("At least one keyword is required. Without a keyword, only the latest German or English news are supported, and categories and the US in English.")
{
}

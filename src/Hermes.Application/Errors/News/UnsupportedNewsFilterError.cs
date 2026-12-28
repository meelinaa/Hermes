namespace Hermes.Application.Errors.News;

/// <summary>
/// Error representing a live news search or an active subscription with languages or countries that the news API does not
/// support, even with a keyword. Maps to HTTP 400 Bad Request with custom Problem Type
/// (https://hermes.dev/problems/unsupported-news-filter).
/// </summary>
/// <remarks>
/// Initializes a new instance of the <see cref="UnsupportedNewsFilterError"/> class.
/// </remarks>
public sealed class UnsupportedNewsFilterError() : DomainError("The news API does not support the selected languages or countries.")
{
}

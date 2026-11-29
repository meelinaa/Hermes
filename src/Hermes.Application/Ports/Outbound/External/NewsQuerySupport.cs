using Hermes.Application.Errors;

namespace Hermes.Application.Ports.Outbound.External;

/// <summary>
/// Describes whether a news provider can answer a query.
/// </summary>
public enum NewsQuerySupport
{
    /// <summary>
    /// The provider can answer the query.
    /// </summary>
    Supported,

    /// <summary>
    /// The provider needs at least one keyword for these filters.
    /// </summary>
    KeywordRequired,

    /// <summary>
    /// The provider does not support the selected languages or countries, even with a keyword.
    /// </summary>
    UnsupportedFilter
}

/// <summary>
/// Converts <see cref="NewsQuerySupport"/> to an error.
/// </summary>
public static class NewsQuerySupportExtensions
{
    /// <summary>
    /// Returns the error that explains to users what they need to change, or null if the provider can answer the query.
    /// </summary>
    /// <param name="support">The result of <see cref="INewsArticleProvider.GetSupport"/>.</param>
    /// <returns>The error, or null.</returns>
    public static DomainError? ToError(this NewsQuerySupport support) => support switch
    {
        NewsQuerySupport.Supported => null,
        NewsQuerySupport.KeywordRequired => new NewsKeywordRequiredError(),
        _ => new UnsupportedNewsFilterError()
    };
}

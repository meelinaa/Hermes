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

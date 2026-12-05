namespace Hermes.Infrastructure.Adapters.Outbound.External.NewsApi.Enums;

/// <summary>
/// The languages of NewsAPI. In lowercase, the names are the values of the parameter <c>language</c>, e.g. "de". They are
/// the codes of ISO 639-1, except "ud" for Urdu.
/// </summary>
public enum NewsApiLanguage
{
    /// <summary>Arabic.</summary>
    Ar,

    /// <summary>German.</summary>
    De,

    /// <summary>English.</summary>
    En,

    /// <summary>Spanish.</summary>
    Es,

    /// <summary>French.</summary>
    Fr,

    /// <summary>Hebrew.</summary>
    He,

    /// <summary>Italian.</summary>
    It,

    /// <summary>Dutch.</summary>
    Nl,

    /// <summary>Norwegian.</summary>
    No,

    /// <summary>Portuguese.</summary>
    Pt,

    /// <summary>Russian.</summary>
    Ru,

    /// <summary>Swedish.</summary>
    Sv,

    /// <summary>Urdu.</summary>
    Ud,

    /// <summary>Chinese.</summary>
    Zh,
}

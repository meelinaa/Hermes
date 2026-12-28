namespace Hermes.Infrastructure.Adapters.Outbound.External.NewsApi.Builders;

/// <summary>
/// Translates the filters of Hermes into the values of NewsAPI. NewsAPI knows fewer categories and languages than Hermes.
/// </summary>
public static class NewsApiFilterMapper
{
    /// <summary>
    /// Returns the category of NewsAPI. NewsAPI only has seven, so all others use <see cref="NewsApiCategory.General"/>.
    /// </summary>
    /// <param name="category">The category of Hermes.</param>
    public static NewsApiCategory ToNewsApi(NewsCategory category) => category switch
    {
        NewsCategory.Business => NewsApiCategory.Business,
        NewsCategory.Entertainment => NewsApiCategory.Entertainment,
        NewsCategory.Health => NewsApiCategory.Health,
        NewsCategory.Science => NewsApiCategory.Science,
        NewsCategory.Sports => NewsApiCategory.Sports,
        NewsCategory.Technology => NewsApiCategory.Technology,
        _ => NewsApiCategory.General,
    };

    /// <summary>
    /// Returns the language of NewsAPI, or <see langword="null"/> if NewsAPI does not support the language.
    /// </summary>
    /// <param name="language">The language of Hermes.</param>
    public static NewsApiLanguage? ToNewsApi(Language language) => language switch
    {
        Language.Arabic => NewsApiLanguage.Ar,
        Language.Chinese => NewsApiLanguage.Zh,
        Language.Dutch => NewsApiLanguage.Nl,
        Language.English => NewsApiLanguage.En,
        Language.French => NewsApiLanguage.Fr,
        Language.German => NewsApiLanguage.De,
        Language.Hebrew => NewsApiLanguage.He,
        Language.Italian => NewsApiLanguage.It,
        Language.Norwegian => NewsApiLanguage.No,
        Language.Portuguese => NewsApiLanguage.Pt,
        Language.Russian => NewsApiLanguage.Ru,
        Language.Spanish => NewsApiLanguage.Es,
        Language.Swedish => NewsApiLanguage.Sv,
        Language.Urdu => NewsApiLanguage.Ud,
        _ => null,
    };

    /// <summary>
    /// Returns the main language of a country in NewsAPI. It is <see langword="null"/> if NewsAPI does not support that
    /// language, or if the country has no clear main language, e.g. Belgium.
    /// </summary>
    /// <param name="country">The country of Hermes.</param>
    public static NewsApiLanguage? GetMainLanguage(Country country) => country switch
    {
        Country.Austria or Country.Germany or Country.Liechtenstein or Country.Switzerland => NewsApiLanguage.De,
        Country.Australia or Country.Canada or Country.India or Country.Ireland or Country.Malta or Country.NewZealand
            or Country.Nigeria or Country.Philippines or Country.Singapore or Country.SouthAfrica or Country.UnitedKingdom
            => NewsApiLanguage.En,
        Country.Argentina or Country.Chile or Country.Colombia or Country.Mexico or Country.Spain => NewsApiLanguage.Es,
        Country.France or Country.Monaco => NewsApiLanguage.Fr,
        Country.Italy or Country.SanMarino or Country.VaticanCity => NewsApiLanguage.It,
        Country.Egypt or Country.SaudiArabia or Country.UnitedArabEmirates => NewsApiLanguage.Ar,
        Country.Brazil or Country.Portugal => NewsApiLanguage.Pt,
        Country.Belarus or Country.Russia => NewsApiLanguage.Ru,
        Country.China or Country.Taiwan => NewsApiLanguage.Zh,
        Country.Israel => NewsApiLanguage.He,
        Country.Netherlands => NewsApiLanguage.Nl,
        Country.Norway => NewsApiLanguage.No,
        Country.Pakistan => NewsApiLanguage.Ud,
        Country.Sweden => NewsApiLanguage.Sv,
        _ => null,
    };

    /// <summary>
    /// Returns the value of a parameter of NewsAPI, e.g. "de" or "business".
    /// </summary>
    /// <param name="value">The category or language of NewsAPI.</param>
    public static string ToParameter<TEnum>(TEnum value)
        where TEnum : struct, Enum => value.ToString().ToLowerInvariant();
}

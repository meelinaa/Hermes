namespace Hermes.WebFrontend.Client.Resources;

/// <summary>
/// Names the values of the news filters in the language of the app. The names are in NewsLabels.resx, e.g. as
/// "Category_Sports", so a new value also needs a name there.
/// </summary>
public static class NewsLabels
{
    private static readonly ResourceManager _names = new(typeof(NewsLabels));

    /// <summary>Returns the name of a category, e.g. "Wirtschaft".</summary>
    public static string Category(NewsCategory category) => Find("Category", category);

    /// <summary>Returns the name of a language, e.g. "Deutsch".</summary>
    public static string Language(Language language) => Find("Language", language);

    /// <summary>Returns the name of a country, e.g. "Deutschland".</summary>
    public static string Country(Country country) => Find("Country", country);

    /// <summary>Returns the short name of a weekday, e.g. "Mo".</summary>
    public static string ShortWeekday(Weekdays day) => Find("Weekday", day);

    /// <inheritdoc cref="ShortWeekday(Weekdays)"/>
    public static string ShortWeekday(DayOfWeek day) => Find("Weekday", day);

    private static string Find<T>(string kind, T value)
        where T : struct, Enum =>
        _names.GetString($"{kind}_{value}", CultureInfo.CurrentUICulture) ?? value.ToString();
}

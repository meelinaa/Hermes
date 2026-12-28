namespace Hermes.WebFrontend.Client.ViewModels;

/// <summary>
/// Describes the settings of a newsletter as text, e.g. for the list of all newsletters.
/// </summary>
public static class NewsletterFormat
{
    private const string NOTHING = "—";

    /// <summary>Returns the title of a newsletter: its keywords, or a text for none.</summary>
    public static string Title(NewsSubscriptionDto newsletter) => Title(newsletter.Keywords);

    /// <summary>Returns the title of a newsletter with these keywords.</summary>
    public static string Title(List<string>? keywords) =>
        keywords is { Count: > 0 } ? string.Join(", ", keywords) : Texts.ListNoKeywords;

    /// <summary>Returns the keywords, e.g. "KI, Technik".</summary>
    public static string Keywords(NewsSubscriptionDto newsletter) => Join(newsletter.Keywords);

    /// <summary>Returns the names of the categories.</summary>
    public static string Categories(NewsSubscriptionDto newsletter) => Join(newsletter.Category, NewsLabels.Category);

    /// <summary>Returns the names of the languages.</summary>
    public static string Languages(NewsSubscriptionDto newsletter) => Join(newsletter.Languages, NewsLabels.Language);

    /// <summary>Returns the names of the countries.</summary>
    public static string Countries(NewsSubscriptionDto newsletter) => Join(newsletter.Countries, NewsLabels.Country);

    /// <summary>Returns the short names of the weekdays, e.g. "Mo, Fr".</summary>
    public static string Weekdays(NewsSubscriptionDto newsletter) => Join(newsletter.SendOnWeekdays.Order().Select(NewsLabels.ShortWeekday));

    /// <summary>Returns the send times, e.g. "08:00, 18:30".</summary>
    public static string Times(NewsSubscriptionDto newsletter) =>
        Join(newsletter.SendAtTimes.Order().Select(time => time.ToString("HH:mm", CultureInfo.InvariantCulture)));

    private static string Join<T>(IEnumerable<T>? values, Func<T, string> label)
        where T : struct, Enum =>
        Join(values?.OrderBy(value => value.ToString()).Select(label));

    private static string Join(IEnumerable<string>? values)
    {
        string text = string.Join(", ", values ?? []);
        return text.Length == 0 ? NOTHING : text;
    }
}

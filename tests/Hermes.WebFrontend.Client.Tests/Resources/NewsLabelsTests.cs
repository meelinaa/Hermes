namespace Hermes.WebFrontend.Client.Tests.Resources;

/// <summary>
/// The names of the news filters (<see cref="NewsLabels"/>). A JavaScript test compares the texts of both languages.
/// </summary>
public sealed class NewsLabelsTests
{
    [Fact]
    public void Names_are_German()
    {
        Assert.Equal("Wirtschaft", NewsLabels.Category(NewsCategory.Business));
        Assert.Equal("Französisch", NewsLabels.Language(Language.French));
        Assert.Equal("Vereinigtes Königreich", NewsLabels.Country(Country.UnitedKingdom));
        Assert.Equal(("Di", "Di"), (NewsLabels.ShortWeekday(Weekdays.Tuesday), NewsLabels.ShortWeekday(DayOfWeek.Tuesday)));
    }

    [Fact]
    [English]
    public void Names_are_English()
    {
        Assert.Equal("Business", NewsLabels.Category(NewsCategory.Business));
        Assert.Equal("French", NewsLabels.Language(Language.French));
        Assert.Equal("United Kingdom", NewsLabels.Country(Country.UnitedKingdom));
        Assert.Equal(("Tue", "Tue"), (NewsLabels.ShortWeekday(Weekdays.Tuesday), NewsLabels.ShortWeekday(DayOfWeek.Tuesday)));
    }

    /// <summary>
    /// Tests that every value has a name. Otherwise, the app would show the one from the code.
    /// </summary>
    [Fact]
    public void Every_value_has_a_name()
    {
        ResourceManager names = new(typeof(NewsLabels));
        string[] expected =
        [
            .. Enum.GetNames<NewsCategory>().Select(name => $"Category_{name}"),
            .. Enum.GetNames<Language>().Select(name => $"Language_{name}"),
            .. Enum.GetNames<Country>().Select(name => $"Country_{name}"),
            .. Enum.GetNames<Weekdays>().Select(name => $"Weekday_{name}"),
        ];

        IEnumerable<string> actual = names.GetResourceSet(CultureInfo.InvariantCulture, createIfNotExists: true, tryParents: false)!
            .Cast<DictionaryEntry>()
            .Select(name => (string)name.Key);

        Assert.Equal(expected.Order(StringComparer.Ordinal), actual.Order(StringComparer.Ordinal));
        Assert.Equal(Enum.GetNames<DayOfWeek>().Order(), Enum.GetNames<Weekdays>().Order());
    }

    /// <summary>
    /// Tests that a value without a name does not break the page.
    /// </summary>
    [Fact]
    public void Unknown_value_has_no_name()
    {
        Assert.Equal("999", NewsLabels.Category((NewsCategory)999));
    }
}

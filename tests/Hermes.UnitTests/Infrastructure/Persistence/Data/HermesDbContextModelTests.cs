namespace Hermes.UnitTests.Infrastructure.Persistence.Data;

/// <summary>
/// Tests the EF model of <see cref="HermesDbContext"/>. Building the model needs no database.
/// </summary>
public sealed class HermesDbContextModelTests
{
    /// <summary>
    /// Tests that the model matches the snapshot of the latest migration, so <c>database update</c> creates exactly the
    /// modelled schema. A change of the model without a migration fails here.
    /// </summary>
    [Fact]
    public void Model_Should_MatchLatestMigration()
    {
        // Arrange
        using HermesDbContext db = UnconnectedDatabase.Create();

        // Act
        bool hasPendingChanges = db.Database.HasPendingModelChanges();

        // Assert
        Assert.False(hasPendingChanges, "The EF model differs from the migration snapshot. Add a migration.");
    }

    /// <summary>
    /// Tests how the lists of a newsletter are stored: as JSON, with the names of enums. Empty texts become empty lists or
    /// null again, depending on the column.
    /// </summary>
    [Fact]
    public void Lists_Should_BeStoredAsJson()
    {
        // Arrange
        using HermesDbContext db = UnconnectedDatabase.Create();
        IEntityType newsletter = db.Model.FindEntityType(typeof(NewsletterSubscription))!;
        ValueConverter Converter(string property) => newsletter.FindProperty(property)!.GetValueConverter()!;

        // Act & Assert
        Assert.Equal("[\"KI\",\"Klima\"]", Converter(nameof(NewsletterSubscription.Keywords)).ConvertToProvider(new List<string> { "KI", "Klima" }));
        Assert.Equal("[\"Technology\"]", Converter(nameof(NewsletterSubscription.Category)).ConvertToProvider(new List<NewsCategory> { NewsCategory.Technology }));
        Assert.Equal("[\"German\"]", Converter(nameof(NewsletterSubscription.Languages)).ConvertToProvider(new List<Language> { Language.German }));
        Assert.Equal("[\"USA\"]", Converter(nameof(NewsletterSubscription.Countries)).ConvertToProvider(new List<Country> { Country.USA }));
        Assert.Equal("[\"Monday\"]", Converter(nameof(NewsletterSubscription.SendOnWeekdays)).ConvertToProvider(new List<Weekdays> { Weekdays.Monday }));
        Assert.Equal("[\"08:30:00\"]", Converter(nameof(NewsletterSubscription.SendAtTimes)).ConvertToProvider(new List<TimeOnly> { new(8, 30) }));

        Assert.Equal([NewsCategory.Science], (IEnumerable<NewsCategory>)Converter(nameof(NewsletterSubscription.Category)).ConvertFromProvider("[\"Science\"]")!);
        Assert.Null(Converter(nameof(NewsletterSubscription.Category)).ConvertFromProvider(string.Empty));
        Assert.Empty((IEnumerable<Weekdays>)Converter(nameof(NewsletterSubscription.SendOnWeekdays)).ConvertFromProvider(" ")!);
        Assert.Empty((IEnumerable<TimeOnly>)Converter(nameof(NewsletterSubscription.SendAtTimes)).ConvertFromProvider("null")!);
    }
}

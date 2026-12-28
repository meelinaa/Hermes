namespace Hermes.UnitTests.Infrastructure.Persistence.Data;

public sealed class HermesDbContextValueComparerTests
{
    [Fact]
    public void ValueComparer_Should_DetectEqualSequences_As_Unchanged()
    {
        // Arrange
        using HermesDbContext ctx = UnconnectedDatabase.Create();
        NewsletterSubscription subscription = NewsletterSubscription.CreateForUser(new UserId(1));
        subscription.SetId(new NewsletterId(1));
        subscription.UpdateFilters(
            ["dotnet", "csharp"],
            [NewsCategory.Technology],
            [Language.German],
            [Country.Germany]);
        subscription.SetSchedule(
            [Weekdays.Monday, Weekdays.Friday],
            [new TimeOnly(8, 0), new TimeOnly(18, 30)]);

        ctx.Attach(subscription);

        // Act - reassign with new List instance containing same elements
        subscription.UpdateFilters(
            ["dotnet", "csharp"],
            [NewsCategory.Technology],
            [Language.German],
            [Country.Germany]);
        subscription.SetSchedule(
            [Weekdays.Monday, Weekdays.Friday],
            [new TimeOnly(8, 0), new TimeOnly(18, 30)]);

        // Assert - EF Core change tracker detects values are identical through ValueComparer
        Microsoft.EntityFrameworkCore.ChangeTracking.EntityEntry<NewsletterSubscription> entry = ctx.Entry(subscription);
        Assert.False(entry.Property(e => e.Keywords).IsModified);
        Assert.False(entry.Property(e => e.Category).IsModified);
        Assert.False(entry.Property(e => e.Languages).IsModified);
        Assert.False(entry.Property(e => e.Countries).IsModified);
        Assert.False(entry.Property(e => e.SendOnWeekdays).IsModified);
        Assert.False(entry.Property(e => e.SendAtTimes).IsModified);
    }

    [Fact]
    public void ValueComparer_Should_DetectModifiedSequences_As_Modified()
    {
        // Arrange
        using HermesDbContext ctx = UnconnectedDatabase.Create();
        NewsletterSubscription subscription = NewsletterSubscription.CreateForUser(new UserId(1));
        subscription.SetId(new NewsletterId(1));
        subscription.UpdateFilters(
            ["ai"],
            [NewsCategory.Science],
            [Language.English],
            [Country.USA]);
        subscription.SetSchedule(
            [Weekdays.Monday],
            [new TimeOnly(9, 0)]);

        ctx.Attach(subscription);

        // Act - update with different elements
        subscription.UpdateFilters(
            ["ai", "machine-learning"],
            [NewsCategory.Science, NewsCategory.Technology],
            [Language.English, Language.German],
            [Country.USA, Country.Germany]);
        subscription.SetSchedule(
            [Weekdays.Monday, Weekdays.Wednesday],
            [new TimeOnly(9, 0), new TimeOnly(17, 0)]);

        // Assert - EF Core change tracker detects changes through ValueComparer
        Microsoft.EntityFrameworkCore.ChangeTracking.EntityEntry<NewsletterSubscription> entry = ctx.Entry(subscription);
        Assert.True(entry.Property(e => e.Keywords).IsModified);
        Assert.True(entry.Property(e => e.Category).IsModified);
        Assert.True(entry.Property(e => e.Languages).IsModified);
        Assert.True(entry.Property(e => e.Countries).IsModified);
        Assert.True(entry.Property(e => e.SendOnWeekdays).IsModified);
        Assert.True(entry.Property(e => e.SendAtTimes).IsModified);
    }

    [Fact]
    public void ValueComparer_Should_Handle_Null_Collections()
    {
        // Arrange
        using HermesDbContext ctx = UnconnectedDatabase.Create();
        NewsletterSubscription subscription = NewsletterSubscription.CreateForUser(new UserId(1));
        subscription.SetId(new NewsletterId(1));
        subscription.UpdateFilters(null, null, null, null);
        subscription.SetSchedule(
            [Weekdays.Monday],
            [new TimeOnly(9, 0)]);

        ctx.Attach(subscription);

        // Act - keep null
        subscription.UpdateFilters(null, null, null, null);

        // Assert
        Microsoft.EntityFrameworkCore.ChangeTracking.EntityEntry<NewsletterSubscription> entry = ctx.Entry(subscription);
        Assert.False(entry.Property(e => e.Keywords).IsModified);
        Assert.False(entry.Property(e => e.Category).IsModified);
        Assert.False(entry.Property(e => e.Languages).IsModified);
        Assert.False(entry.Property(e => e.Countries).IsModified);
    }
}

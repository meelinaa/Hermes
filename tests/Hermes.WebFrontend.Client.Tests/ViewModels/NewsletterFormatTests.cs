namespace Hermes.WebFrontend.Client.Tests.ViewModels;

/// <summary>
/// Unit tests verifying the texts of <see cref="NewsletterFormat"/>.
/// </summary>
public sealed class NewsletterFormatTests
{
    [Fact]
    public void Texts_Should_DescribeAllSettings()
    {
        // Arrange
        NewsSubscriptionDto dto = new()
        {
            Id = 1,
            Keywords = ["AI", "Tech"],
            Category = [NewsCategory.Technology, NewsCategory.Business],
            Languages = [Language.German],
            Countries = [Country.Germany],
            SendOnWeekdays = [Weekdays.Monday, Weekdays.Friday],
            SendAtTimes = [new TimeOnly(8, 30)],
            IsEnabled = true
        };

        // Assert
        Assert.Equal("AI, Tech", NewsletterFormat.Title(dto));
        Assert.Equal("AI, Tech", NewsletterFormat.Keywords(dto));
        Assert.Contains("Technologie", NewsletterFormat.Categories(dto));
        Assert.Contains("Deutsch", NewsletterFormat.Languages(dto));
        Assert.Contains("Deutschland", NewsletterFormat.Countries(dto));
        Assert.Equal("Mo, Fr", NewsletterFormat.Weekdays(dto));
        Assert.Equal("08:30", NewsletterFormat.Times(dto));
    }
}

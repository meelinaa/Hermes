namespace Hermes.WebFrontend.Client.Tests.Resources;

/// <summary>
/// What is different in the English app, apart from the texts.
/// </summary>
[English]
public sealed class EnglishAppTests
{
    private static readonly TimeZoneInfo _berlin = TimeZoneInfo.FindSystemTimeZoneById("Europe/Berlin");

    /// <summary>
    /// Tests that the month is a word. "7/12" would be another day in some countries.
    /// </summary>
    [Fact]
    public void Dates_contain_the_name_of_the_month()
    {
        // Arrange
        NewsSubscriptionDto newsletter = new()
        {
            IsEnabled = true,
            Keywords = ["Climate"],
            SendOnWeekdays = [Weekdays.Monday, Weekdays.Sunday],
            SendAtTimes = [new TimeOnly(8, 0)],
            NextDeliveryUtc = new DateTime(2026, 12, 7, 7, 0, 0, DateTimeKind.Utc),
        };
        NewsletterDeliveryDto delivery = new()
        {
            ScheduledAtUtc = new DateTime(2026, 12, 7, 7, 0, 0, DateTimeKind.Utc),
            SentAtUtc = new DateTime(2026, 12, 7, 7, 1, 0, DateTimeKind.Utc),
            Status = "Sent",
            FailedAttempts = 2,
        };

        // Act
        NewsletterPoster poster = NewsletterPoster.Create(newsletter, 1, new DateTimeOffset(2026, 12, 3, 9, 0, 0, TimeSpan.Zero), _berlin);
        NewsletterDeliveryRow row = NewsletterDeliveryRow.Create(delivery, _berlin);

        // Assert
        Assert.Equal(("next delivery Mon 7 Dec", "Mon, Sun", "All categories"), (poster.Caption, poster.Days, poster.Topics));
        Assert.Equal(("Sent", "Mon, 7 Dec 2026, 08:00", "Sent at 08:01, after 2 failed attempts."), (row.Status, row.When, row.Detail));
    }

    /// <summary>
    /// Tests that the feed starts with English news, and that saving them without filters creates a newsletter with the same news.
    /// </summary>
    [Fact]
    public async Task Latest_news_are_English()
    {
        // Arrange
        Mock<INewsFeedApiClient> news = new();
        FakeWebsite api = new();
        LiveFeedViewModel feed = new(news.Object, new NewsSubscriptionApiClient(api.Api), new FakeWebsite(FakeWebsite.Erika).Session, Mock.Of<IToastNotificationService>());
        List<NewsPreviewRequestDto> searches = [];
        news.Setup(client => client.GetPreviewArticlesAsync(Moq.Capture.In(searches), It.IsAny<CancellationToken>()))
            .ReturnsAsync(ApiResult<IReadOnlyList<NewsArticleDto>>.Success([]));
        api.Answer("""{ "id": 1 }""");

        // Act
        await feed.InitializeAsync();
        await feed.SaveAsSubscriptionAsync();

        // Assert
        Assert.Equal([Language.English], Assert.Single(searches).Languages!);
        Assert.Contains(",\"languages\":[\"english\"],", Assert.Single(api.Requests));
    }

    /// <summary>
    /// Tests an error of the API with a wait time, and one with the names of the wrong inputs.
    /// </summary>
    [Fact]
    public async Task Errors_are_English()
    {
        // Arrange
        using HttpResponseMessage tooMany = new(HttpStatusCode.TooManyRequests);
        tooMany.Headers.RetryAfter = new RetryConditionHeaderValue(TimeSpan.FromSeconds(45));
        using HttpResponseMessage invalid = new(HttpStatusCode.BadRequest)
        {
            Content = JsonContent.Create(new { errors = new Dictionary<string, string[]> { ["sendAtTimes"] = [], ["Countries[0]"] = [] } }),
        };

        // Act & Assert
        Assert.Equal("Those were too many attempts. Please try again in 45 seconds.", (await ApiResponseReader.ReadErrorAsync(tooMany)).Message);
        Assert.Equal("Please check these inputs: Delivery times, Countries.", (await ApiResponseReader.ReadErrorAsync(invalid)).Message);
    }
}

using System.Net;
using System.Text;
using AngleSharp.Dom;
using Bunit;
using Hermes.WebFrontend.Client.ApiModels;
using Hermes.WebFrontend.Client.Components.Newsletter;
using Hermes.WebFrontend.Client.Services.Api;
using Hermes.WebFrontend.Client.Tests.Infrastructure;
using Hermes.WebFrontend.Client.ViewModels;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;
using Xunit;

namespace Hermes.WebFrontend.Client.Tests.Components.Newsletter;

/// <summary>
/// The preview and the delivery history below a saved newsletter (<see cref="NewsletterActivity"/>).
/// </summary>
public sealed class NewsletterActivityTests : BunitContext
{
    private const string DELIVERIES = "GET /api/v1/users/42/newsletter-subscriptions/3/deliveries";
    private const string PREVIEW = "GET /api/v1/users/42/newsletter-subscriptions/3/preview";

    private const string FIRST_PAGE =
        """
        { "items": [
            { "scheduledAtUtc": "2026-12-07T07:00:00Z", "sentAtUtc": "2026-12-07T07:00:12Z", "status": "Sent", "failedAttempts": 0 },
            { "scheduledAtUtc": "2026-12-06T07:00:00Z", "sentAtUtc": null, "status": "Skipped", "failedAttempts": 0 }
          ], "page": 1, "pageSize": 10, "hasNextPage": true }
        """;

    private const string SECOND_PAGE =
        """
        { "items": [ { "scheduledAtUtc": "2026-12-05T07:00:00Z", "sentAtUtc": null, "status": "Failed", "failedAttempts": 3 } ],
          "page": 2, "pageSize": 10, "hasNextPage": false }
        """;

    private const string ARTICLES =
        """
        { "subject": "Hermes Newsletter (#3) — 08.12.2026", "articles": [
            { "category": "science", "title": "Neue Züge", "content": "Sie sind schneller.", "url": "https://news.test/1", "imageUrl": "https://img.test/1.jpg" },
            { "category": "Demo", "title": "Erfunden", "content": "", "url": "", "imageUrl": "" }
          ] }
        """;

    private readonly FakeWebsite _api = new();
    private readonly Dictionary<string, Queue<Func<HttpResponseMessage>>> _answers = [];

    public NewsletterActivityTests()
    {
        FakeTimeProvider time = new(new DateTimeOffset(2026, 12, 8, 9, 0, 0, TimeSpan.Zero));
        time.SetLocalTimeZone(TimeZoneInfo.FindSystemTimeZoneById("Europe/Berlin"));
        Services.AddTransient(_ => new NewsletterActivityViewModel(
            new NewsSubscriptionApiClient(_api.Api), new FakeWebsite(FakeWebsite.Erika).Session, time));
        _api.Respond = () =>
        {
            string request = _api.Requests[^1];
            Queue<Func<HttpResponseMessage>> answers = _answers.Single(answer => request.StartsWith(answer.Key, StringComparison.Ordinal)).Value;
            return Task.FromResult(answers.Dequeue()());
        };
    }

    [Fact]
    public void History_Should_ShowDeliveries_AndLoadOlderOnes()
    {
        // Arrange
        Answer(DELIVERIES, FIRST_PAGE);
        Answer(DELIVERIES, SECOND_PAGE);

        // Act
        IRenderedComponent<NewsletterActivity> activity = RenderActivity();

        // Assert
        Assert.Equal(
            [
                "Mo, 07.12.2026, 08:00|Verschickt|Um 08:00 verschickt.",
                "So, 06.12.2026, 08:00|Nichts verschickt|Es gab keine passenden Artikel, der Newsletter war pausiert, oder die Adresse war nicht bestätigt.",
            ],
            Rows(activity));
        Assert.Equal("2026-12-07T07:00:00Z", activity.Find(".nl-history__when").GetAttribute("datetime"));
        Assert.Contains("nl-history__item--sent", activity.Find(".nl-history__item").ClassList);
        Assert.Equal([$"{DELIVERIES}?page=1&pageSize=10"], _api.Requests);

        // Act & Assert: older ones
        Button(activity, "Ältere laden").Click();
        activity.WaitForAssertion(() => Assert.Equal(3, Rows(activity).Count));
        Assert.Equal("Sa, 05.12.2026, 08:00|Fehlgeschlagen|Nach 3 Fehlversuchen nicht verschickt.", Rows(activity)[2]);
        Assert.Equal($"{DELIVERIES}?page=2&pageSize=10", _api.Requests[^1]);
        Assert.DoesNotContain(activity.FindAll("button"), button => button.TextContent.Trim() == "Ältere laden");
    }

    [Fact]
    public void History_Should_SayWhenNothingWasDueYet()
    {
        Answer(DELIVERIES, """{ "items": [], "page": 1, "pageSize": 10, "hasNextPage": false }""");

        IRenderedComponent<NewsletterActivity> activity = RenderActivity();

        Assert.Contains("Noch keine Zustellungen.", activity.Find("[aria-labelledby=nl-history-title]").TextContent);
        Assert.Empty(activity.FindAll(".nl-history"));
    }

    [Fact]
    public void History_Should_OfferRetry_When_LoadingFails()
    {
        // Arrange
        _answers[DELIVERIES] = new([() => throw new HttpRequestException("Failed to fetch")]);
        Answer(DELIVERIES, FIRST_PAGE);
        IRenderedComponent<NewsletterActivity> activity = RenderActivity();
        Assert.NotEmpty(activity.Find("[aria-labelledby=nl-history-title] [role=alert]").TextContent);

        // Act
        Button(activity, "Erneut versuchen").Click();

        // Assert: the same page again
        activity.WaitForAssertion(() => Assert.Equal(2, Rows(activity).Count));
        Assert.Equal([$"{DELIVERIES}?page=1&pageSize=10", $"{DELIVERIES}?page=1&pageSize=10"], _api.Requests);
    }

    /// <summary>
    /// The preview uses up a live search, so it is only loaded on request. It shows the subject and the articles like the mail.
    /// </summary>
    [Fact]
    public void Preview_Should_ShowSubjectAndArticles_OnRequest()
    {
        // Arrange
        Answer(DELIVERIES, FIRST_PAGE);
        Answer(PREVIEW, ARTICLES);
        IRenderedComponent<NewsletterActivity> activity = RenderActivity();
        Assert.DoesNotContain(_api.Requests, request => request.StartsWith(PREVIEW, StringComparison.Ordinal));

        // Act
        Button(activity, "Vorschau laden").Click();

        // Assert
        activity.WaitForAssertion(() => Assert.NotEmpty(activity.FindAll(".nl-preview__item")));
        Assert.Equal("Betreff Hermes Newsletter (#3) — 08.12.2026", activity.Find(".nl-preview__subject").TextContent.Trim());
        IReadOnlyList<IElement> articles = activity.FindAll(".nl-preview__item");
        Assert.Equal(["science", "Demo"], articles.Select(article => article.QuerySelector(".nl-preview__category")!.TextContent));
        IElement link = articles[0].QuerySelector("h3 a")!;
        Assert.Equal(("Neue Züge", "https://news.test/1", "_blank", "noopener noreferrer"),
            (link.TextContent, link.GetAttribute("href"), link.GetAttribute("target"), link.GetAttribute("rel")));
        Assert.Equal(("https://img.test/1.jpg", ""), (articles[0].QuerySelector("img")!.GetAttribute("src"), articles[0].QuerySelector("img")!.GetAttribute("alt")));
        Assert.Equal("Sie sind schneller.", articles[0].QuerySelector(".nl-preview__text")!.TextContent);
        Assert.Equal("Erfunden", articles[1].QuerySelector("h3")!.TextContent.Trim());
        Assert.Null(articles[1].QuerySelector("a, img, .nl-preview__text"));
        Assert.NotNull(Button(activity, "Vorschau aktualisieren"));
    }

    [Fact]
    public void Preview_Should_SayWhenNoMailWouldBeSent()
    {
        Answer(DELIVERIES, FIRST_PAGE);
        Answer(PREVIEW, """{ "subject": "Hermes Newsletter (#3) — 08.12.2026", "articles": [] }""");
        IRenderedComponent<NewsletterActivity> activity = RenderActivity();

        Button(activity, "Vorschau laden").Click();

        activity.WaitForAssertion(() => Assert.Contains(
            "Gerade gibt es keine passenden Artikel. Jetzt würde keine Mail verschickt.", activity.Find(".nl-preview [role=status]").TextContent));
        Assert.Empty(activity.FindAll(".nl-preview__item"));
    }

    /// <summary>
    /// The button stays, so users can try again, e.g. on the next day.
    /// </summary>
    [Fact]
    public void Preview_Should_ExplainLimit_When_ItIsReached()
    {
        // Arrange
        Answer(DELIVERIES, FIRST_PAGE);
        _answers[PREVIEW] = new([() => new HttpResponseMessage(HttpStatusCode.TooManyRequests)
        {
            Content = new StringContent(
                $$"""{ "type": "{{HermesApiProblemTypeConstants.NEWS_PREVIEW_LIMIT_REACHED}}", "detail": "English" }""",
                Encoding.UTF8,
                "application/problem+json"),
        }]);
        IRenderedComponent<NewsletterActivity> activity = RenderActivity();

        // Act
        Button(activity, "Vorschau laden").Click();

        // Assert
        activity.WaitForAssertion(() => Assert.NotEmpty(activity.Find("[aria-labelledby=nl-preview-title] [role=alert]").TextContent));
        Assert.DoesNotContain("English", activity.Find("[aria-labelledby=nl-preview-title] [role=alert]").TextContent);
        Assert.NotNull(Button(activity, "Vorschau laden"));
    }

    private void Answer(string request, string json)
    {
        if (!_answers.TryGetValue(request, out Queue<Func<HttpResponseMessage>>? answers))
            _answers[request] = answers = new();
        answers.Enqueue(() => new HttpResponseMessage { Content = new StringContent(json, Encoding.UTF8, "application/json") });
    }

    private IRenderedComponent<NewsletterActivity> RenderActivity()
    {
        IRenderedComponent<NewsletterActivity> activity = Render<NewsletterActivity>(parameters => parameters.Add(p => p.NewsletterId, 3));
        activity.WaitForAssertion(() => Assert.Empty(activity.FindAll("[aria-labelledby=nl-history-title] [role=status]")));
        return activity;
    }

    private static List<string> Rows(IRenderedComponent<NewsletterActivity> activity) =>
        [
            .. activity.FindAll(".nl-history__item").Select(row => string.Join('|',
                row.Children.Select(part => part.TextContent.Trim())))
        ];

    private static IElement Button(IRenderedComponent<NewsletterActivity> activity, string text) =>
        activity.FindAll("button").Single(button => button.TextContent.Trim() == text);
}

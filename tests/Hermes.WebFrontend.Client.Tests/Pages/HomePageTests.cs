using AngleSharp.Dom;
using Bunit;
using Hermes.WebFrontend.Client.Pages;
using Hermes.WebFrontend.Client.Services.Api;
using Hermes.WebFrontend.Client.Services.User;
using Hermes.WebFrontend.Client.Tests.Infrastructure;
using Hermes.WebFrontend.Client.ViewModels;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;
using Moq;
using Xunit;

namespace Hermes.WebFrontend.Client.Tests.Pages;

/// <summary>
/// The home page shows a poster for each newsletter (Swiss Poster 2.0). A click opens its settings.
/// </summary>
public sealed class HomePageTests : BunitContext
{
    private const string NEWSLETTERS =
        """
        { "items": [
            { "id": 7, "keywords": ["KI", "Energie"], "category": ["Technology"], "sendOnWeekdays": ["Monday", "Friday"],
              "sendAtTimes": ["18:30:00", "07:00:00"], "isEnabled": true, "nextDeliveryUtc": "2026-12-03T17:30:00Z" },
            { "id": 9, "sendOnWeekdays": ["Sunday"], "sendAtTimes": ["06:00:00"], "isEnabled": false, "nextDeliveryUtc": null }
          ], "page": 1, "totalCount": 2, "totalPages": 1, "hasNextPage": false }
        """;

    private readonly FakeWebsite _api = new();

    [Fact]
    public void Page_Should_ShowPosterForEachNewsletter()
    {
        // Act
        IRenderedComponent<Home> page = RenderPage(NEWSLETTERS);

        // Assert
        IReadOnlyList<IElement> posters = page.FindAll("article.newsletter-poster");
        // Only the title is a link, so its name is its visible text (WCAG 2.5.3). It covers the whole poster.
        IReadOnlyList<IElement> links = page.FindAll(".newsletter-poster__link");
        Assert.Equal(["/news-settings/7?from=home", "/news-settings/9?from=home"], links.Select(link => link.GetAttribute("href")));
        Assert.Equal(["KI, Energie bearbeiten", "Ohne Schlagworte bearbeiten"], links.Select(link => link.TextContent));
        Assert.All(links, link => Assert.Equal("H3", link.ParentElement!.TagName));
        Assert.Equal(["aktiv", "pausiert"], page.FindAll(".newsletter-poster__status").Select(status => status.TextContent));
        Assert.Equal(["18:30.", "Pause."], page.FindAll(".newsletter-poster__time").Select(time => time.TextContent));
        Assert.Equal(["nächste Zustellung heute", "keine Zustellung"], page.FindAll(".newsletter-poster__day").Select(day => day.TextContent));
        Assert.Equal(["Mo, Fr", "07:00 · 18:30", "Technologie"], posters[0].QuerySelectorAll("dd").Select(fact => fact.TextContent));
        Assert.Contains("newsletter-poster--paused", posters[1].ClassList);
        Assert.Equal(["rotate(105)", "rotate(277.5)"], MarksOf(posters[0]));
        Assert.Equal(["rotate(90)"], MarksOf(posters[1]));
        Assert.Equal("02.", page.Find(".home-posters__count").TextContent);
        Assert.Equal("/news-settings/new?from=home", page.Find(".home-posters__add").GetAttribute("href"));
        Assert.Empty(page.FindAll(".home-posters__more"));
        Assert.Equal("false", page.Find("section.home-posters").GetAttribute("aria-busy"));
    }

    [Fact]
    public void Page_Should_LinkToAllNewsletters_When_ThereAreMore()
    {
        // Act
        IRenderedComponent<Home> page = RenderPage(NEWSLETTERS.Replace("\"hasNextPage\": false", "\"hasNextPage\": true", StringComparison.Ordinal));

        // Assert
        Assert.Equal("/news-settings", page.Find(".home-posters__more").GetAttribute("href"));
    }

    /// <summary>
    /// Without newsletters, the page explains what they are and how to create the first one.
    /// </summary>
    [Fact]
    public void Page_Should_OfferFirstNewsletter_When_ThereIsNone()
    {
        // Act
        IRenderedComponent<Home> page = RenderPage("""{ "items": [], "page": 1, "totalCount": 0, "totalPages": 0 }""");

        // Assert
        Assert.Empty(page.FindAll(".newsletter-poster__link"));
        Assert.Equal("/news-settings/new?from=home", page.Find(".home-posters__cta").GetAttribute("href"));
        Assert.Equal("00.", page.Find(".home-posters__count").TextContent);
    }

    [Fact]
    public async Task Page_Should_OfferRetry_When_NewslettersCannotBeLoaded()
    {
        // Arrange
        _api.Fail("offline");
        IRenderedComponent<Home> page = RenderPage(null);
        Assert.Equal(ConnectionProblem.MESSAGE, page.Find(".hermes-error p").TextContent);
        Assert.Empty(page.FindAll(".home-posters__count"));

        // Act
        _api.Answer(NEWSLETTERS);
        await page.Find(".hermes-error button").ClickAsync();

        // Assert
        page.WaitForAssertion(() => Assert.Equal(2, page.FindAll(".newsletter-poster__link").Count));
        Assert.Empty(page.FindAll(".hermes-error"));
    }

    /// <summary>
    /// While loading, screen readers hear that the newsletters are coming, and the page shows placeholders.
    /// </summary>
    [Fact]
    public void Page_Should_ShowPlaceholders_WhileLoading()
    {
        // Arrange
        TaskCompletionSource<HttpResponseMessage> answer = new();
        _api.Respond = () => answer.Task;

        // Act
        IRenderedComponent<Home> page = RenderPage(null, waitUntilLoaded: false);

        // Assert
        Assert.Equal("true", page.Find("section.home-posters").GetAttribute("aria-busy"));
        Assert.Equal("Newsletter werden geladen …", page.Find("[role=status]").TextContent);
        Assert.Equal(2, page.FindAll(".home-posters__skeleton").Count);
        Assert.Empty(page.FindAll(".home-posters__count"));
        answer.SetResult(new HttpResponseMessage { Content = new StringContent(NEWSLETTERS) });
        page.WaitForAssertion(() => Assert.Equal(2, page.FindAll(".newsletter-poster__link").Count));
    }

    /// <param name="answer">The answer of the API, or <see langword="null"/> if the test has set it.</param>
    /// <param name="waitUntilLoaded">Whether to wait until the newsletters are loaded.</param>
    private IRenderedComponent<Home> RenderPage(string? answer, bool waitUntilLoaded = true)
    {
        if (answer is not null)
            _api.Answer(answer);

        // Thursday, 3 December 2026, 10:00 in Berlin
        FakeTimeProvider time = new(new DateTimeOffset(2026, 12, 3, 9, 0, 0, TimeSpan.Zero));
        time.SetLocalTimeZone(TimeZoneInfo.FindSystemTimeZoneById("Europe/Berlin"));
        Mock<IUserApiClient> users = new();
        users.Setup(api => api.GetUserProfileAsync(42, It.IsAny<CancellationToken>()))
            .ReturnsAsync(ApiResult<Hermes.WebFrontend.Client.ApiModels.UserScopeDto>.Failure("offline"));
        Services.AddSingleton(new HomeViewModel(
            users.Object, new NewsSubscriptionApiClient(_api.Api), new FakeWebsite(FakeWebsite.Erika).Session, new UserProfileRefreshStore(), time));

        IRenderedComponent<Home> page = Render<Home>();
        if (waitUntilLoaded)
            page.WaitForAssertion(() => Assert.Equal("false", page.Find("section.home-posters").GetAttribute("aria-busy")));
        return page;
    }

    private static IEnumerable<string?> MarksOf(IElement poster) =>
        poster.QuerySelectorAll(".newsletter-poster__mark").Select(mark => mark.GetAttribute("transform"));
}

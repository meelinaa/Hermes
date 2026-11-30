using AngleSharp.Dom;
using AngleSharp.Html.Dom;
using Bunit;
using Hermes.WebFrontend.Client.Components;
using Hermes.WebFrontend.Client.Services.Api;
using Hermes.WebFrontend.Client.Services.Notifications;
using Hermes.WebFrontend.Client.Tests.Infrastructure;
using Hermes.WebFrontend.Client.ViewModels;
using Microsoft.Extensions.DependencyInjection;
using Moq;
using Xunit;

namespace Hermes.WebFrontend.Client.Tests.Components;

/// <summary>
/// bUnit tests verifying the list of newsletters: what <see cref="NewsSettingsPanel"/> shows, its filters, its pages, and
/// its actions. Only the answers of the API are replaced.
/// </summary>
public sealed class NewsSettingsPanelTests : BunitContext
{
    private const string NEWSLETTER =
        """
        { "id": 7, "keywords": ["KI", "Energie"], "category": ["Technology", "Business"], "languages": ["German"],
          "countries": ["Germany"], "sendOnWeekdays": ["Friday", "Monday"], "sendAtTimes": ["18:30:00", "08:00:00"],
          "isEnabled": true }
        """;

    private readonly FakeWebsite _api = new();

    /// <summary>
    /// Tests that all settings of a newsletter are shown in German, and that missing ones are marked.
    /// </summary>
    [Fact]
    public void Panel_Should_ShowNewsletters()
    {
        // Act
        IRenderedComponent<NewsSettingsPanel> panel = RenderPanel(
            $$"""{ "items": [{{NEWSLETTER}}, { "id": 8, "isEnabled": false }], "page": 1, "totalCount": 2, "totalPages": 1 }""");

        // Assert
        IReadOnlyList<IElement> newsletters = panel.FindAll(".news-settings-card");
        Assert.Equal(["KI, Energie", "Ohne Schlagworte"], newsletters.Select(newsletter => newsletter.QuerySelector("h2")!.TextContent));
        Assert.Equal(
            ["KI, Energie", "Wirtschaft, Technologie", "Deutsch", "Deutschland", "Mo, Fr", "08:00, 18:30"],
            newsletters[0].QuerySelectorAll("dd").Select(setting => setting.TextContent));
        Assert.Equal(Enumerable.Repeat("—", 6), newsletters[1].QuerySelectorAll("dd").Select(setting => setting.TextContent));
        Assert.Equal([true, false], panel.FindAll("[role=switch]").Select(button => ((IHtmlInputElement)button).IsChecked));
        Assert.Equal(
            ["/news-settings/7", "/news-settings/8"],
            newsletters.Select(newsletter => newsletter.QuerySelector("a")!.GetAttribute("href")));
        Assert.Equal("Seite 1 von 1 (2 Einträge)", panel.Find(".news-settings-pageinfo").TextContent);
        Assert.All(["Zurück", "Weiter"], button => Assert.True(FindButton(panel, button).HasAttribute("disabled")));
    }

    /// <summary>
    /// Tests that the number of newsletters is also correct German if there is only one.
    /// </summary>
    [Fact]
    public void Panel_Should_UseSingular_When_ThereIsOneNewsletter()
    {
        IRenderedComponent<NewsSettingsPanel> panel = RenderPanel(
            $$"""{ "items": [{{NEWSLETTER}}], "page": 1, "totalCount": 1, "totalPages": 1 }""");

        Assert.Equal("Seite 1 von 1 (1 Eintrag)", panel.Find(".news-settings-pageinfo").TextContent);
    }

    /// <summary>
    /// Tests that an empty list explains whether there are no newsletters or whether the filters do not match any.
    /// </summary>
    [Fact]
    public async Task Panel_Should_ExplainEmptyList()
    {
        // Act & Assert: no newsletters
        IRenderedComponent<NewsSettingsPanel> panel = RenderPanel("""{ "items": [], "page": 1, "totalCount": 0, "totalPages": 0 }""");
        Assert.StartsWith("Noch keine News-Konfiguration.", panel.Find(".news-settings-muted").TextContent);

        // Act & Assert: no matching ones
        await panel.Find("[type=search]").InputAsync("Klima");
        await panel.Find("form").SubmitAsync();
        Assert.Equal("Keine Einträge für die aktuellen Filter.", panel.Find(".news-settings-muted").TextContent);
    }

    /// <summary>
    /// Tests that users can try again if the list could not be loaded.
    /// </summary>
    [Fact]
    public async Task Panel_Should_LoadAgain_When_LoadingFailed()
    {
        // Arrange
        IRenderedComponent<NewsSettingsPanel> panel = RenderPanel(answer: null);
        Assert.Equal(ConnectionProblem.MESSAGE, panel.Find(".hermes-error p").TextContent);
        Assert.Empty(panel.FindAll(".news-settings-card"));

        // Act
        _api.Answer($$"""{ "items": [{{NEWSLETTER}}], "page": 1, "totalCount": 1, "totalPages": 1 }""");
        await FindButton(panel, "Erneut versuchen").ClickAsync();

        // Assert
        Assert.Single(panel.FindAll(".news-settings-card"));
        Assert.Empty(panel.FindAll(".hermes-error"));
    }

    /// <summary>
    /// Tests that each filter shows the first page again, because the current one may not exist with it. The search text
    /// may contain any characters. The filters are only visible when the user needs them.
    /// </summary>
    [Fact]
    public async Task Filters_Should_LoadFirstPage()
    {
        // Arrange
        const string SEARCH = "&q=Klima%20%26%20Energie";
        IRenderedComponent<NewsSettingsPanel> panel = RenderPanel(CreatePage(2));
        IElement toggle = panel.Find(".news-settings-filter-toggle");
        Assert.Equal(("false", true), (toggle.GetAttribute("aria-expanded"), panel.Find("form").HasAttribute("hidden")));

        // Act
        await toggle.ClickAsync();
        await panel.Find("[type=search]").InputAsync(" Klima & Energie ");
        await panel.Find("form").SubmitAsync();
        await panel.FindAll("select")[0].ChangeAsync(FindOption(panel, "Technologie"));
        await panel.FindAll("select")[1].ChangeAsync(FindOption(panel, "ID absteigend"));
        await panel.FindAll("select")[2].ChangeAsync(FindOption(panel, "50"));
        await panel.FindAll("select")[0].ChangeAsync(FindOption(panel, "Alle"));

        // Assert
        Assert.Equal(("true", false), (panel.Find(".news-settings-filter-toggle").GetAttribute("aria-expanded"), panel.Find("form").HasAttribute("hidden")));
        string category = $"&category={FindOption(panel, "Technologie")}";
        Assert.Equal(
            [
                "?page=1&pageSize=20&sort=id",
                $"?page=1&pageSize=20&sort=id{SEARCH}",
                $"?page=1&pageSize=20&sort=id{SEARCH}{category}",
                $"?page=1&pageSize=20&sort=-id{SEARCH}{category}",
                $"?page=1&pageSize=50&sort=-id{SEARCH}{category}",
                $"?page=1&pageSize=50&sort=-id{SEARCH}",
            ],
            _api.Requests.Select(request => request[request.IndexOf('?', StringComparison.Ordinal)..]));
    }

    /// <summary>
    /// Tests that users can turn the pages, but not beyond the first or last one.
    /// </summary>
    [Fact]
    public async Task Pages_Should_BeTurned()
    {
        // Arrange
        IRenderedComponent<NewsSettingsPanel> panel = RenderPanel(CreatePage(1));
        Assert.Equal(("Seite 1 von 3 (41 Einträge)", true, false), GetPageState(panel));

        // Act & Assert
        _api.Answer(CreatePage(2));
        await FindButton(panel, "Weiter").ClickAsync();
        Assert.Equal(("Seite 2 von 3 (41 Einträge)", false, false), GetPageState(panel));

        _api.Answer(CreatePage(3));
        await FindButton(panel, "Weiter").ClickAsync();
        Assert.Equal(("Seite 3 von 3 (41 Einträge)", false, true), GetPageState(panel));

        _api.Answer(CreatePage(2));
        await FindButton(panel, "Zurück").ClickAsync();
        Assert.Equal(("Seite 2 von 3 (41 Einträge)", false, false), GetPageState(panel));
        Assert.Equal(
            ["page=1", "page=2", "page=3", "page=2"],
            _api.Requests.Select(request => request.Split('?', '&')[1]));
    }

    [Fact]
    public async Task Switch_Should_TurnNewsletterOff()
    {
        // Arrange
        IRenderedComponent<NewsSettingsPanel> panel = RenderPanel(CreatePage(1));

        // Act
        await panel.Find("[role=switch]").ChangeAsync(false);

        // Assert
        Assert.Equal("""PATCH /api/v1/users/42/newsletter-subscriptions/7 {"isEnabled":false}""", _api.Requests[^1]);
        Assert.False(((IHtmlInputElement)panel.Find("[role=switch]")).IsChecked);
    }

    /// <summary>
    /// Tests that a newsletter is only deleted after a confirmation, and that the list is loaded again.
    /// </summary>
    [Fact]
    public async Task Newsletter_Should_BeDeleted_When_Confirmed()
    {
        // Arrange
        const string DELETE = "[aria-label='„KI, Energie“ löschen']";
        IRenderedComponent<NewsSettingsPanel> panel = RenderPanel(CreatePage(1));

        // Act & Assert: the user changes their mind
        await panel.Find(DELETE).ClickAsync();
        Assert.StartsWith("Willst du den Newsletter „KI, Energie“ wirklich löschen?", panel.Find(".hermes-dialog__text").TextContent.Trim());
        await FindButton(panel, "Abbrechen").ClickAsync();
        Assert.Single(_api.Requests);

        // Act & Assert: the user confirms it
        await panel.Find(DELETE).ClickAsync();
        await FindButton(panel, "Löschen").ClickAsync();
        Assert.Equal(
            ["DELETE /api/v1/users/42/newsletter-subscriptions/7", "GET /api/v1/users/42/newsletter-subscriptions?page=1&pageSize=20&sort=id"],
            _api.Requests.Skip(1));
        Assert.Empty(panel.FindAll(".hermes-dialog__text"));
    }

    /// <param name="answer">The answer of the API, or <see langword="null"/> if it is offline.</param>
    private IRenderedComponent<NewsSettingsPanel> RenderPanel(string? answer)
    {
        if (answer is null)
            _api.Fail("offline");
        else
            _api.Answer(answer);

        JSInterop.Mode = JSRuntimeMode.Loose;
        Services.AddSingleton(new NewsSettingsViewModel(
            new NewsSubscriptionApiClient(_api.Api),
            new FakeWebsite(FakeWebsite.Erika).Session,
            Mock.Of<IToastNotificationService>()));
        IRenderedComponent<NewsSettingsPanel> panel = Render<NewsSettingsPanel>();
        panel.WaitForAssertion(() => Assert.Empty(panel.FindAll("[aria-busy=true]")));
        return panel;
    }

    /// <summary>Creates one of three pages.</summary>
    private static string CreatePage(int page) =>
        $$"""{ "items": [{{NEWSLETTER}}], "page": {{page}}, "totalCount": 41, "totalPages": 3, "hasNextPage": {{(page < 3 ? "true" : "false")}} }""";

    private static IElement FindButton(IRenderedComponent<NewsSettingsPanel> panel, string text) =>
        Assert.Single(panel.FindAll("button"), button => button.TextContent.Trim() == text);

    private static string FindOption(IRenderedComponent<NewsSettingsPanel> panel, string text) =>
        Assert.Single(panel.FindAll("option"), option => option.TextContent == text).GetAttribute("value")!;

    private static (string Text, bool IsFirst, bool IsLast) GetPageState(IRenderedComponent<NewsSettingsPanel> panel) =>
        (panel.Find(".news-settings-pageinfo").TextContent,
            FindButton(panel, "Zurück").HasAttribute("disabled"),
            FindButton(panel, "Weiter").HasAttribute("disabled"));
}

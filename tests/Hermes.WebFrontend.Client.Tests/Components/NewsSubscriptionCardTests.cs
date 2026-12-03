using Bunit;
using Bunit.TestDoubles;
using Hermes.WebFrontend.Client.Components;
using Hermes.WebFrontend.Client.Pages;
using Hermes.WebFrontend.Client.Services.Api;
using Hermes.WebFrontend.Client.Tests.Infrastructure;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Hermes.WebFrontend.Client.Tests.Components;

/// <summary>
/// bUnit tests verifying the newsletter form in <see cref="NewsSubscriptionCard"/>.
/// </summary>
public sealed class NewsSubscriptionCardTests : BunitContext, IAsyncLifetime
{
    private const string KEYWORDS = "#ns-keywords";

    private readonly FakeWebsite _website = new(FakeWebsite.Erika);

    public NewsSubscriptionCardTests()
    {
        JSInterop.Mode = JSRuntimeMode.Loose;
        Services.AddHermesClientServices(new Uri("http://localhost/"));
        Services.AddSingleton(_website.Session);
        Services.ConfigureHttpClientDefaults(client => client.ConfigurePrimaryHttpMessageHandler(() => _website));
    }

    /// <summary>The user is known, so the first request is the one of the form.</summary>
    public async Task InitializeAsync()
    {
        await _website.Session.GetUserAsync();
        _website.Requests.Clear();
    }

    Task IAsyncLifetime.DisposeAsync() => Task.CompletedTask;

    private IRenderedComponent<NewsSubscriptionCard> RenderForm(int? id) =>
        Render<NewsSubscriptionCard>(parameters => parameters.Add(form => form.Id, id));

    /// <summary>
    /// Tests that the inputs stay when the page is rendered again (F17). Changes in the list used to reset them while the
    /// user was typing, e.g. when the answer for another newsletter arrived late.
    /// </summary>
    [Fact]
    public void Inputs_Should_Stay_When_PageIsRenderedAgain()
    {
        // Arrange
        _website.Answer("""{ "id": 7, "keywords": ["Wetter"] }""");
        IRenderedComponent<NewsSubscriptionCard> form = RenderForm(7);
        form.WaitForElement(KEYWORDS).Input("Klima");

        // Act
        form.Render(parameters => parameters.Add(component => component.Id, 7));

        // Assert
        Assert.Equal("Klima", form.Find(KEYWORDS).GetAttribute("value"));
        Assert.Equal(["GET /api/v1/users/42/newsletter-subscriptions/7"], _website.Requests);
    }

    /// <summary>
    /// Tests that the form always shows the newsletter from the address. The history of the browser can open another one
    /// without the list in between. Otherwise, the user would change the wrong newsletter.
    /// </summary>
    [Fact]
    public void Form_Should_ShowOtherNewsletter_When_AddressChanges()
    {
        // Arrange
        _website.Answer("""{ "id": 7, "keywords": ["Wetter"] }""");
        IRenderedComponent<NewsletterPage> page = Render<NewsletterPage>(parameters => parameters.Add(form => form.Id, 7));
        Assert.Equal("Wetter", page.WaitForElement(KEYWORDS).GetAttribute("value"));

        // Act
        _website.Answer("""{ "id": 8, "keywords": ["Sport"] }""");
        page.Render(parameters => parameters.Add(form => form.Id, 8));

        // Assert
        page.WaitForAssertion(() => Assert.Equal("Sport", page.Find(KEYWORDS).GetAttribute("value")));
    }

    /// <summary>
    /// The preview and the deliveries only appear below a newsletter that could be loaded. Otherwise, the page would show a
    /// second error for the same problem.
    /// </summary>
    [Fact]
    public void Page_Should_ShowActivityOnlyBelowLoadedNewsletter()
    {
        // Arrange
        _website.Fail("offline");
        IRenderedComponent<NewsletterPage> page = Render<NewsletterPage>(parameters => parameters.Add(form => form.Id, 7));
        page.WaitForAssertion(() => Assert.Single(page.FindAll("[role=alert]")));
        Assert.Empty(page.FindAll(".nl-activity"));

        // Act
        _website.Respond = () => Task.FromResult(new HttpResponseMessage
        {
            Content = new StringContent(_website.Requests[^1].Contains("/deliveries", StringComparison.Ordinal)
                ? """{ "items": [], "page": 1, "pageSize": 10, "hasNextPage": false }"""
                : """{ "id": 7, "keywords": ["Wetter"] }"""),
        });
        page.Find("[role=alert] button").Click();

        // Assert
        page.WaitForAssertion(() => Assert.Contains("Noch keine Zustellungen.", page.Find("[aria-labelledby=nl-history-title]").TextContent));
        Assert.Equal(2, page.FindAll(".nl-activity").Count);
        Assert.Contains("GET /api/v1/users/42/newsletter-subscriptions/7/deliveries?page=1&pageSize=10", _website.Requests);
    }

    /// <summary>
    /// Tests that the user can try again if the newsletter could not be loaded. Meanwhile, there is no form that could
    /// replace the newsletter with empty values.
    /// </summary>
    [Fact]
    public void Form_Should_AppearAfterTryingAgain_When_LoadingFails()
    {
        // Arrange
        _website.Fail("offline");
        IRenderedComponent<NewsSubscriptionCard> form = RenderForm(7);
        form.WaitForAssertion(() => Assert.Contains(ConnectionProblem.MESSAGE, form.Find("[role=alert]").TextContent));
        Assert.Empty(form.FindAll(KEYWORDS));

        // Act
        _website.Answer("""{ "id": 7, "keywords": ["Wetter"] }""");
        form.Find("[role=alert] button").Click();

        // Assert
        Assert.Equal("Wetter", form.WaitForElement(KEYWORDS).GetAttribute("value"));
        Assert.Empty(form.FindAll("[role=alert]"));
    }

    /// <summary>
    /// Tests that the list opens after saving, without asking about unsaved changes. Going back does not open the form
    /// again. If saving fails, the form stays open.
    /// </summary>
    [Fact]
    public async Task List_Should_Open_When_NewsletterIsSaved()
    {
        // Arrange
        BunitNavigationManager navigation = (BunitNavigationManager)Services.GetRequiredService<NavigationManager>();
        navigation.NavigateTo("/news-settings/new");
        IRenderedComponent<NewsSubscriptionCard> form = RenderForm(null);
        form.Find(KEYWORDS).Input("Klima");
        form.FindAll("button").First(button => button.TextContent.Trim() == "Mo").Click();
        Assert.Equal("Newsletter für diese Konfiguration senden", form.Find("label[for=ns-enabled]").TextContent);

        // Act & Assert: error. This waits until everything is done.
        _website.Fail("offline");
        await form.Find(".user-profile-submit").ClickAsync();
        Assert.Equal(ConnectionProblem.MESSAGE, form.Find("[role=alert]").TextContent);
        Assert.Empty(form.FindAll(".hermes-dialog__title"));
        Assert.Equal("http://localhost/news-settings/new", navigation.Uri);

        // Act & Assert: success
        TaskCompletionSource<string> nextPage = new();
        navigation.LocationChanged += (_, change) => nextPage.TrySetResult(change.Location);
        _website.Answer("""{ "userId": 42, "subscriptionId": 99 }""");
        form.Find(".user-profile-submit").Click();
        Assert.Equal("http://localhost/news-settings", await nextPage.Task.WaitAsync(TimeSpan.FromSeconds(10)));
        Assert.Equal("/news-settings", Assert.Single(navigation.History).Uri);
    }

    /// <summary>
    /// Tests that a newsletter opened from its poster on the home page leads back there: with the link and after saving.
    /// </summary>
    [Fact]
    public async Task Home_Should_Open_When_NewsletterFromHomeIsSaved()
    {
        // Arrange
        BunitNavigationManager navigation = (BunitNavigationManager)Services.GetRequiredService<NavigationManager>();
        navigation.NavigateTo("/news-settings/7?from=home");
        _website.Answer("""{ "id": 7, "keywords": ["Wetter"], "sendOnWeekdays": ["Monday"], "sendAtTimes": ["09:00:00"] }""");
        IRenderedComponent<NewsletterPage> page = Render<NewsletterPage>(parameters => parameters.Add(form => form.Id, 7));
        page.WaitForElement(KEYWORDS).Input("Klima");
        AngleSharp.Dom.IElement back = page.Find("a.hermes-button");
        Assert.Equal(("/home", "← Zurück zur Startseite"), (back.GetAttribute("href"), back.TextContent));

        // Act
        TaskCompletionSource<string> nextPage = new();
        navigation.LocationChanged += (_, change) => nextPage.TrySetResult(change.Location);
        _website.Answer("", System.Net.HttpStatusCode.NoContent);
        page.Find(".user-profile-submit").Click();

        // Assert
        Assert.Equal("http://localhost/home", await nextPage.Task.WaitAsync(TimeSpan.FromSeconds(10)));
        Assert.Equal("/home", Assert.Single(navigation.History).Uri);
    }

    /// <summary>
    /// Tests that only the home page can be chosen as the way back. Other values lead to the list, so a link cannot send the
    /// user to another website after saving.
    /// </summary>
    [Theory]
    [InlineData("/news-settings/7")]
    [InlineData("/news-settings/7?from=https://example.com")]
    [InlineData("/news-settings/7?from=HOME")]
    public void List_Should_BeWayBack_When_NewsletterWasNotOpenedFromHome(string address)
    {
        // Arrange
        Services.GetRequiredService<NavigationManager>().NavigateTo(address);
        _website.Answer("""{ "id": 7, "keywords": ["Wetter"] }""");

        // Act
        IRenderedComponent<NewsletterPage> page = Render<NewsletterPage>(parameters => parameters.Add(form => form.Id, 7));

        // Assert
        AngleSharp.Dom.IElement back = page.Find("a.hermes-button");
        Assert.Equal(("/news-settings", "← Zurück zur Übersicht"), (back.GetAttribute("href"), back.TextContent));
    }
}

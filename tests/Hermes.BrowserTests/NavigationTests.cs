using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace Hermes.BrowserTests;

/// <summary>
/// Tests opening pages in a real browser.
/// </summary>
public sealed class NavigationTests(BrowserFixture fixture) : BrowserTest(fixture)
{
    /// <summary>
    /// Tests that the navigation does not hide the top of any page, and that no page is too wide (F27). The sizes are a small
    /// phone, a tablet, a small window, and a computer. The tests only check whether it would be possible to click on the
    /// heading, which also means that nothing covers it.
    /// </summary>
    [Theory]
    [InlineData(320, 640)]
    [InlineData(820, 1180)]
    [InlineData(1000, 700)]
    [InlineData(1280, 720)]
    public async Task Navigation_never_hides_the_page(int width, int height)
    {
        // Arrange
        await Page.SetViewportSizeAsync(width, height);
        await RegisterAsync();

        foreach (string path in new[] { "/home", "/feed", "/news-settings", "/user-settings", "/unknown" })
        {
            // Act
            await Page.GotoAsync(path);
            ILocator heading = Page.GetByRole(AriaRole.Heading).First;
            await Expect(heading).ToBeVisibleAsync();

            // Assert
            await heading.ClickAsync(new LocatorClickOptions { Trial = true });
            Assert.Equal(0, await Page.EvaluateAsync<int>("document.documentElement.scrollWidth - document.documentElement.clientWidth"));
        }
    }

    /// <summary>
    /// Tests that phones show a burger button instead of the links. It opens the menu, and choosing a page closes it again.
    /// Like in a dialog, Escape closes it as well, and the keyboard continues at the button.
    /// </summary>
    [Fact]
    public async Task Burger_menu_leads_to_the_pages_on_a_phone()
    {
        // Arrange
        await Page.SetViewportSizeAsync(390, 844);
        await RegisterAsync();
        ILocator menu = Page.GetByLabel("Hauptmenü");
        ILocator burger = Page.Locator(".hermes-top-nav__burger");
        await Expect(menu).ToBeHiddenAsync();

        // Act & Assert: choose a page
        await Button("Menü öffnen").ClickAsync();
        await Expect(burger).ToHaveAttributeAsync("aria-expanded", "true");
        await menu.GetByRole(AriaRole.Link, new() { Name = "News" }).ClickAsync();
        await Expect(Page).ToHaveURLAsync("/news-settings");
        await Expect(menu).ToBeHiddenAsync();

        // Act & Assert: Escape
        await Button("Menü öffnen").ClickAsync();
        await menu.GetByRole(AriaRole.Link, new() { Name = "Feed" }).FocusAsync();
        await Page.Keyboard.PressAsync("Escape");
        await Expect(menu).ToBeHiddenAsync();
        await Expect(Button("Menü öffnen")).ToBeFocusedAsync();
    }

    /// <summary>
    /// Tests that computers show the links of the navigation and no burger button.
    /// </summary>
    [Fact]
    public async Task Links_are_shown_on_a_computer()
    {
        await Page.SetViewportSizeAsync(1280, 720);
        await RegisterAsync();

        await Expect(Page.GetByLabel("Hauptmenü")).ToBeVisibleAsync();
        await Expect(Page.Locator(".hermes-top-nav__burger")).ToBeHiddenAsync();
    }

    /// <summary>
    /// Tests that each page has its own title (F28), and that opening it moves the focus to its heading (A11Y-3), so screen
    /// readers read it. The titles used to be empty, so tabs and bookmarks only showed the address.
    /// </summary>
    [Fact]
    public async Task Pages_have_titles_and_move_the_focus_to_their_heading()
    {
        // Act & Assert: without the navigation
        await Page.GotoAsync("/login");
        await Expect(Page).ToHaveTitleAsync("Anmelden — Hermes");
        await Page.GetByRole(AriaRole.Link, new() { Name = "Jetzt registrieren" }).ClickAsync();
        await AssertPageAsync("Registrieren — Hermes", "Registrieren");

        // Act & Assert: with the navigation
        await RegisterAsync();
        foreach ((string link, string title, string heading) in new[]
        {
            ("Feed", "Live Feed — Hermes", "Live News Feed"),
            ("News", "News-Einstellungen — Hermes", "News"),
            ("Benutzer", "Profil — Hermes", "Profil & Sicherheit"),
            ("Home", "Home — Hermes", "Willkommen Erika."),
        })
        {
            await Page.GetByLabel("Hauptmenü").GetByRole(AriaRole.Link, new() { Name = link }).ClickAsync();
            await AssertPageAsync(title, heading);
        }

        // Act & Assert: the newsletter form
        await Page.GotoAsync("/news-settings");
        await Page.GetByRole(AriaRole.Link, new() { Name = "Neue News-Einstellung" }).ClickAsync();
        await AssertPageAsync("Neue News-Einstellung — Hermes", "News");

        async Task AssertPageAsync(string title, string heading)
        {
            await Expect(Page).ToHaveTitleAsync(title);
            await Expect(Page.GetByRole(AriaRole.Heading, new() { Name = heading, Level = 1, Exact = true })).ToBeFocusedAsync();
        }
    }

    /// <summary>
    /// Tests that users see that the app is loading, and that they can reload the page if it does not start (F16). It used
    /// to stay empty. Here, one of the files is missing that the app needs to start.
    /// </summary>
    [Fact]
    public async Task Page_can_be_reloaded_if_the_app_does_not_start()
    {
        // Arrange
        const string FILE = "**/_framework/dotnet.native*";
        ILocator message = Page.GetByText("Hermes wird geladen …");
        ILocator reload = Button("Seite neu laden");
        await Page.RouteAsync(FILE, route => route.AbortAsync());

        // Act & Assert: the button appears later, so this skips the time
        await Page.GotoAsync("/login");
        await Expect(message).ToBeVisibleAsync();
        await Expect(reload).ToBeHiddenAsync();
        await Page.EvaluateAsync("document.getAnimations().forEach(animation => animation.finish())");
        await Expect(reload).ToBeVisibleAsync();

        // Act & Assert: reload
        await Page.UnrouteAsync(FILE);
        await reload.ClickAsync();
        await Expect(Button("Anmelden")).ToBeVisibleAsync();
        await Expect(message).ToBeHiddenAsync();
    }

    /// <summary>
    /// Tests that users notice if the app has crashed, and that they can start it again (F16). Nothing used to be visible.
    /// Here, the app crashes because it could not load one of its files.
    /// </summary>
    [Fact]
    public async Task Crash_is_visible_until_the_page_is_reloaded()
    {
        // Arrange
        const string FILE = "**/hermes-session*.js";
        ILocator message = Page.GetByText("In Hermes ist ein Fehler aufgetreten.");
        await Page.RouteAsync(FILE, route => route.AbortAsync());

        // Act & Assert: crash
        await Page.GotoAsync("/login");
        await Expect(message).ToBeVisibleAsync();

        // Act & Assert: reload
        await Page.UnrouteAsync(FILE);
        await Button("Neu laden").ClickAsync();
        await Expect(Button("Anmelden")).ToBeVisibleAsync();
        await Expect(message).ToBeHiddenAsync();
    }

    /// <summary>
    /// Tests that unknown addresses show a helpful page (F10) instead of an error.
    /// </summary>
    [Fact]
    public async Task Unknown_address_shows_a_page_with_a_link_to_the_start_page()
    {
        // Arrange
        await RegisterAsync();

        // Act
        IResponse? response = await Page.GotoAsync("/unknown");

        // Assert
        Assert.Equal(404, response?.Status);
        await Expect(Page.GetByRole(AriaRole.Heading, new() { Name = "404 — Seite nicht gefunden" })).ToBeVisibleAsync();
        await Page.GetByRole(AriaRole.Link, new() { Name = "Zurück zur Startseite" }).ClickAsync();
        await Expect(Page).ToHaveURLAsync("/home");
    }
}

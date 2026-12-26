namespace Hermes.BrowserTests;

/// <summary>
/// Tests opening pages in a real browser.
/// </summary>
public sealed class NavigationTests(BrowserFixture fixture) : BrowserTest(fixture)
{
    private const string DOTNET_RUNTIME = "**/_framework/dotnet.native*";
    private const string SESSION_SCRIPT = "**/hermes-session*.js";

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
    /// Tests that computers show no burger button, but the name of the app on the left, the links in the middle, and the
    /// settings on the right. All links and buttons have the same height and are on the same level.
    /// </summary>
    [Theory]
    [InlineData(920)]
    [InlineData(1280)]
    [InlineData(1920)]
    public async Task Links_are_in_the_middle_on_a_computer(int width)
    {
        // Arrange
        await Page.SetViewportSizeAsync(width, 720);
        await RegisterAsync();
        await Expect(Page.Locator(".hermes-top-nav__burger")).ToBeHiddenAsync();

        // Act
        LocatorBoundingBoxResult brand = await GetBoxAsync(Page.Locator(".hermes-top-nav__brand"));
        LocatorBoundingBoxResult menu = await GetBoxAsync(Page.GetByLabel("Hauptmenü"));
        LocatorBoundingBoxResult[] controls = await Task.WhenAll(
            (await Page.Locator(".hermes-top-nav__item, .hermes-top-nav__actions button").AllAsync()).Select(GetBoxAsync));

        // Assert
        float right = controls.Max(control => control.X + control.Width);
        Assert.Equal(24, brand.X, tolerance: 1);
        Assert.Equal(width / 2.0, menu.X + (menu.Width / 2.0), tolerance: 1);
        Assert.Equal(width - 24, right, tolerance: 1);
        Assert.All(controls, control => Assert.Equal((48, controls[0].Y), (control.Height, control.Y)));
    }

    /// <summary>
    /// Tests that the button for signing out is on the right, on the same level as the title of the profile page.
    /// </summary>
    [Fact]
    public async Task Sign_out_is_next_to_the_title_of_the_profile()
    {
        // Arrange
        await Page.SetViewportSizeAsync(1280, 720);
        await RegisterAsync();
        await Page.GotoAsync("/user-settings");

        // Act
        LocatorBoundingBoxResult title = await GetBoxAsync(Page.GetByRole(AriaRole.Heading, new() { Name = "Profil & Sicherheit" }));
        LocatorBoundingBoxResult button = await GetBoxAsync(Button("Abmelden"));

        // Assert: the content is 1100 pixels wide, with a margin of 24 pixels inside.
        Assert.Equal(title.Y + (title.Height / 2), button.Y + (button.Height / 2), tolerance: 1);
        Assert.Equal(title.X + 1052, button.X + button.Width, tolerance: 1);
    }

    private static async Task<LocatorBoundingBoxResult> GetBoxAsync(ILocator element) =>
        await element.BoundingBoxAsync() ?? throw new InvalidOperationException("The element is not visible.");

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
        ILocator message = Page.GetByText("Hermes wird geladen …");
        ILocator reload = Button("Seite neu laden");
        await Page.RouteAsync(DOTNET_RUNTIME, route => route.AbortAsync());

        // Act & Assert: the button appears later, so this skips the time
        await Page.GotoAsync("/login");
        await Expect(message).ToBeVisibleAsync();
        await Expect(reload).ToBeHiddenAsync();
        await Page.EvaluateAsync("document.getAnimations().forEach(animation => animation.finish())");
        await Expect(reload).ToBeVisibleAsync();

        // Act & Assert: reload
        await Page.UnrouteAsync(DOTNET_RUNTIME);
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
        ILocator message = Page.GetByText("In Hermes ist ein Fehler aufgetreten.");
        await Page.RouteAsync(SESSION_SCRIPT, route => route.AbortAsync());

        // Act & Assert: crash
        await Page.GotoAsync("/login");
        await Expect(message).ToBeVisibleAsync();

        // Act & Assert: reload
        await Page.UnrouteAsync(SESSION_SCRIPT);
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

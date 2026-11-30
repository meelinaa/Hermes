using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace Hermes.BrowserTests;

/// <summary>
/// Tests opening pages in a real browser.
/// </summary>
public sealed class NavigationTests(BrowserFixture fixture) : BrowserTest(fixture)
{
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

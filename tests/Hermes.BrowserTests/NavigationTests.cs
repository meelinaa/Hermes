using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace Hermes.BrowserTests;

/// <summary>
/// Tests opening pages in a real browser.
/// </summary>
public sealed class NavigationTests(BrowserFixture fixture) : BrowserTest(fixture)
{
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

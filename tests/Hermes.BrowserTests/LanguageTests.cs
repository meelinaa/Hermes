using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace Hermes.BrowserTests;

/// <summary>
/// Tests the website in a Danish browser. The website is always in German, but .NET uses the language of the browser, and
/// Danish times have a dot instead of a colon.
/// </summary>
public sealed class LanguageTests(BrowserFixture fixture) : BrowserTest(fixture, language: "da-DK")
{
    private readonly BrowserFixture _fixture = fixture;

    /// <summary>
    /// Tests that the time of a newsletter is still there when it is edited, and that saving works (L38).
    /// </summary>
    [Fact]
    public async Task Newsletter_can_be_edited()
    {
        // Arrange
        await _fixture.VerifyEmailAsync(await RegisterAsync());
        await Page.GotoAsync("/news-settings/new");
        await Page.GetByLabel("Schlagworte").FillAsync("Klima");
        await Button("Mo").ClickAsync();
        await Button("News-Konfiguration speichern").ClickAsync();
        await Expect(Page.GetByRole(AriaRole.Heading, new() { Name = "Klima" })).ToBeVisibleAsync();

        // Act
        await Page.GetByRole(AriaRole.Link, new() { Name = "„Klima“ bearbeiten" }).ClickAsync();

        // Assert
        await Expect(Page.GetByLabel("Uhrzeit 1")).ToHaveValueAsync("10:00");
        await Page.GetByLabel("Schlagworte").FillAsync("Energie");
        await Button("News-Konfiguration speichern").ClickAsync();
        await Expect(Page.GetByRole(AriaRole.Heading, new() { Name = "Energie" })).ToBeVisibleAsync();
    }
}

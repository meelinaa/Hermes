namespace Hermes.BrowserTests.Usability;

/// <summary>
/// Tests the website in a Danish browser. The website has no Danish texts, so it is in German at first. .NET would use the
/// language of the browser, and Danish times have a dot instead of a colon.
/// </summary>
public sealed class LanguageTests(BrowserFixture fixture) : BrowserTest(fixture, language: "da-DK")
{
    private readonly BrowserFixture _fixture = fixture;

    /// <summary>
    /// Tests that the time of a newsletter is still there when it is edited, and that saving works.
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

    /// <summary>
    /// Tests that the button with the flag changes the language of the whole app, and also of a new tab.
    /// </summary>
    [Fact]
    public async Task Language_can_be_changed()
    {
        // Arrange
        await RegisterAsync();
        await Expect(Page.GetByRole(AriaRole.Heading, new() { Name = "Willkommen Erika." })).ToBeVisibleAsync();

        // Act
        await Button("Sprache: Deutsch (Klicken zum Wechseln)").ClickAsync();

        // Assert
        await Expect(Page.GetByRole(AriaRole.Heading, new() { Name = "Welcome Erika." })).ToBeVisibleAsync();
        await Expect(Page.Locator("html")).ToHaveAttributeAsync("lang", "en");
        IPage page = await Browser.NewPageAsync();
        await page.GotoAsync("/news-settings/new");
        await Expect(page.GetByRole(AriaRole.Heading, new() { Name = "New newsletter" })).ToBeVisibleAsync();
        await page.GetByLabel("Keywords", new() { Exact = true }).FillAsync("Climate");
        await Button(page, "Save newsletter").ClickAsync();
        await Expect(page.GetByRole(AriaRole.Alert)).ToHaveTextAsync("Choose at least one delivery day.");

        // Act: back to German. Nothing has been saved, so the browser asks first.
        page.Dialog += (_, dialog) => dialog.AcceptAsync();
        await Button(page, "Language: English (click to change)").ClickAsync();

        // Assert
        await Expect(page.GetByRole(AriaRole.Heading, new() { Name = "Neue News-Einstellung" })).ToBeVisibleAsync();
    }
}

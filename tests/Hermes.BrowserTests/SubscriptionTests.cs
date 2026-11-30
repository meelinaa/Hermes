using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace Hermes.BrowserTests;

/// <summary>
/// Tests managing newsletters in a real browser.
/// </summary>
public sealed class SubscriptionTests(BrowserFixture fixture) : BrowserTest(fixture)
{
    private readonly BrowserFixture _fixture = fixture;

    /// <summary>
    /// Tests that users can create a newsletter and turn it off. Both must still be there after reloading the page.
    /// </summary>
    [Fact]
    public async Task Newsletter_can_be_created_and_turned_off()
    {
        // Arrange
        await _fixture.VerifyEmailAsync(await RegisterAsync());

        // Act & Assert: create
        await Page.GotoAsync("/news-settings");
        await Button("Neue News-Einstellung").ClickAsync();
        await Page.GetByLabel("Schlagworte").FillAsync("Klima, Energie");
        await Button("Mo").ClickAsync();
        await Button("News-Konfiguration speichern").ClickAsync();
        ILocator title = Page.GetByRole(AriaRole.Heading, new() { Name = "Klima, Energie" });
        await Expect(title).ToBeVisibleAsync();
        ILocator state = Page.GetByRole(AriaRole.Switch, new() { Name = "E-Mail-Versand umschalten" });
        await Expect(state).ToBeCheckedAsync();

        // Act & Assert: turn off
        await state.SetCheckedAsync(false, new() { Force = true });
        await Expect(Page.GetByText("deaktiviert")).ToBeVisibleAsync();
        await Page.ReloadAsync();
        await Expect(title).ToBeVisibleAsync();
        await Expect(state).Not.ToBeCheckedAsync();
    }
}

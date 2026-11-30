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
        // Act & Assert: create
        ILocator title = await CreateNewsletterAsync();
        ILocator state = Page.GetByRole(AriaRole.Switch, new() { Name = "E-Mail-Versand umschalten" });
        await Expect(state).ToBeCheckedAsync();

        // Act & Assert: turn off
        await state.SetCheckedAsync(false, new() { Force = true });
        await Expect(Page.GetByText("deaktiviert")).ToBeVisibleAsync();
        await Page.ReloadAsync();
        await Expect(title).ToBeVisibleAsync();
        await Expect(state).Not.ToBeCheckedAsync();
    }

    /// <summary>
    /// Tests that users can create a newsletter on a phone (F27). The navigation used to hide the button for this, and
    /// scrolling did not help. Playwright only clicks on elements that nothing else covers.
    /// </summary>
    [Fact]
    public async Task Newsletter_can_be_created_on_a_phone()
    {
        await Page.SetViewportSizeAsync(360, 740);

        await CreateNewsletterAsync();
    }

    /// <summary>
    /// Tests that the switch shows its real state if turning off a newsletter fails (F16). Otherwise, users would believe
    /// that they get no more mails. The newsletters stay visible. While offline, an error used to replace the whole page.
    /// </summary>
    [Fact]
    public async Task Newsletter_stays_on_if_turning_it_off_fails()
    {
        // Arrange
        const string API = "**/api/**";
        ILocator title = await CreateNewsletterAsync();
        ILocator state = Page.GetByRole(AriaRole.Switch, new() { Name = "E-Mail-Versand umschalten" });
        await Page.RouteAsync(API, route => route.AbortAsync());

        // Act & Assert: offline
        await state.ClickAsync(new() { Force = true });
        await Expect(Page.GetByText("Hermes ist gerade nicht erreichbar.")).ToBeVisibleAsync();
        await Expect(title).ToBeVisibleAsync();
        await Expect(state).ToBeCheckedAsync();

        // Act & Assert: online again
        await Page.UnrouteAsync(API);
        await state.ClickAsync(new() { Force = true });
        await Expect(Page.GetByText("deaktiviert")).ToBeVisibleAsync();
        await Expect(state).Not.ToBeCheckedAsync();
    }

    /// <summary>
    /// Tests that newsletters are only deleted after the user has confirmed this (F12).
    /// </summary>
    [Fact]
    public async Task Newsletter_is_only_deleted_after_confirming()
    {
        // Arrange
        ILocator title = await CreateNewsletterAsync();
        ILocator delete = Button("Löschen");
        ILocator dialog = Page.GetByRole(AriaRole.Dialog, new() { Name = "Newsletter löschen" });

        // Act & Assert: cancel
        await delete.ClickAsync();
        await Expect(dialog).ToContainTextAsync("„Klima, Energie“");
        await dialog.GetByRole(AriaRole.Button, new() { Name = "Abbrechen" }).ClickAsync();
        await Expect(dialog).ToBeHiddenAsync();
        await Page.ReloadAsync();
        await Expect(title).ToBeVisibleAsync();

        // Act & Assert: confirm
        await delete.ClickAsync();
        await dialog.GetByRole(AriaRole.Button, new() { Name = "Löschen", Exact = true }).ClickAsync();
        await Expect(title).ToBeHiddenAsync();
        await Page.ReloadAsync();
        await Expect(Page.GetByText("Noch keine News-Konfiguration.")).ToBeVisibleAsync();
    }

    /// <returns>The title in the list.</returns>
    private async Task<ILocator> CreateNewsletterAsync()
    {
        await _fixture.VerifyEmailAsync(await RegisterAsync());
        await Page.GotoAsync("/news-settings");
        await Button("Neue News-Einstellung").ClickAsync();
        await Page.GetByLabel("Schlagworte").FillAsync("Klima, Energie");
        await Button("Mo").ClickAsync();
        await Button("News-Konfiguration speichern").ClickAsync();
        ILocator title = Page.GetByRole(AriaRole.Heading, new() { Name = "Klima, Energie" });
        await Expect(title).ToBeVisibleAsync();
        return title;
    }
}

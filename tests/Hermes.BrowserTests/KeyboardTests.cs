using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace Hermes.BrowserTests;

/// <summary>
/// Tests using Hermes with the keyboard in a real browser.
/// </summary>
public sealed class KeyboardTests(BrowserFixture fixture) : BrowserTest(fixture)
{
    private readonly BrowserFixture _fixture = fixture;

    /// <summary>
    /// Tests that Enter sends all forms (A11Y-2). Except for the search in the feed, it used to do nothing.
    /// </summary>
    [Fact]
    public async Task Enter_sends_forms()
    {
        // Act & Assert: register
        string email = $"{Guid.NewGuid():N}@example.test";
        await Page.GotoAsync("/register");
        await Page.GetByLabel("Name").FillAsync("Erika");
        await Page.GetByLabel("E-Mail").FillAsync(email);
        await FillAndSendAsync("Passwort", PASSWORD);
        await Expect(Page).ToHaveURLAsync("/home");

        // Act & Assert: profile
        await Page.GotoAsync("/user-settings");
        await FillAndSendAsync("Name", "Max");
        await Expect(Page.GetByText("Profil erfolgreich gespeichert.")).ToBeVisibleAsync();

        // Act & Assert: feed
        await Page.GotoAsync("/feed");
        await FillAndSendAsync("Suchbegriffe", "Klima");
        await Expect(Page.GetByText("Bereit für deine Suche")).ToBeHiddenAsync();

        // Act & Assert: newsletter form
        await _fixture.VerifyEmailAsync(email);
        await Page.GotoAsync("/news-settings/new");
        await Button("Mo").ClickAsync();
        await FillAndSendAsync("Schlagworte", "Klima");
        await Expect(Page.GetByRole(AriaRole.Heading, new() { Name = "Klima" })).ToBeVisibleAsync();

        // Act & Assert: filters of the list
        await Button("Filter anzeigen").ClickAsync();
        await FillAndSendAsync("Suche (Schlagworte)", "Wetter");
        await Expect(Page.GetByText("Keine Einträge für die aktuellen Filter.")).ToBeVisibleAsync();

        // Act & Assert: sign in. Only Hermes checks the address, so its message appears instead of one from the browser.
        await SignOutAsync(Page);
        await Page.GetByLabel("E-Mail-Adresse").FillAsync("wrong");
        await FillAndSendAsync("Passwort", PASSWORD);
        await Expect(Page.GetByRole(AriaRole.Alert)).ToContainTextAsync("E-Mail");
        await Page.GetByLabel("E-Mail-Adresse").FillAsync(email);
        await FillAndSendAsync("Passwort", PASSWORD);
        await Expect(Page).ToHaveURLAsync("/home");
    }

    /// <summary>
    /// Tests that Enter in a dropdown does not send the form around it, e.g. while searching for a language.
    /// </summary>
    [Fact]
    public async Task Enter_in_a_dropdown_does_not_send_the_form()
    {
        // Arrange
        await RegisterAsync();
        await Page.GotoAsync("/news-settings/new");
        ILocator dropdown = Page.Locator("details", new() { HasText = "Noch keine Sprache gewählt" });
        await dropdown.Locator("summary").PressAsync("Enter");

        // Act
        await FillAndSendAsync("Sprachen durchsuchen…", "Deutsch");
        ILocator german = Page.GetByLabel("Deutsch", new() { Exact = true });
        await german.PressAsync("Enter");

        // Assert: the form would show an error, because no day is selected. The app handles the keys one after the other.
        await german.PressAsync("Space");
        await Expect(Page.Locator("summary", new() { HasText = "Deutsch" })).ToBeVisibleAsync();
        Assert.Equal(0, await Page.GetByRole(AriaRole.Alert).CountAsync());
    }

    private async Task FillAndSendAsync(string label, string text)
    {
        ILocator input = Page.GetByLabel(label, new() { Exact = true });
        await input.FillAsync(text);
        await input.PressAsync("Enter");
    }
}

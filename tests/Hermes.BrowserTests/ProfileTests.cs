using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace Hermes.BrowserTests;

/// <summary>
/// Tests the profile page in a real browser.
/// </summary>
public sealed class ProfileTests(BrowserFixture fixture) : BrowserTest(fixture)
{
    private readonly BrowserFixture _fixture = fixture;

    /// <summary>
    /// Tests that users can verify their address with the code from the mail, after entering a wrong one.
    /// </summary>
    [Fact]
    public async Task Address_can_be_verified_with_the_code()
    {
        // Arrange
        await _fixture.SaveVerificationCodeAsync(await RegisterAsync(), 123456);
        await Page.GotoAsync("/user-settings");
        await Expect(Page.GetByText("Nicht verifiziert", new() { Exact = true })).ToBeVisibleAsync();
        await Button("E-Mail verifizieren").ClickAsync();
        ILocator dialog = Page.GetByRole(AriaRole.Dialog, new() { Name = "E-Mail-Verifizierung" });
        ILocator code = dialog.GetByLabel("Verifizierungscode eingeben");

        // Act & Assert: wrong code
        await code.FillAsync("654321");
        await Button("Code bestätigen").ClickAsync();
        await Expect(dialog.GetByRole(AriaRole.Alert)).ToBeVisibleAsync();

        // Act & Assert: correct code
        await code.FillAsync("123456");
        await Button("Code bestätigen").ClickAsync();
        await Expect(dialog).ToBeHiddenAsync();
        await Expect(Page.GetByText("Verifiziert", new() { Exact = true })).ToBeVisibleAsync();
    }
}

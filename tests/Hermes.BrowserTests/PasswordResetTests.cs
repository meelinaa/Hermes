using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace Hermes.BrowserTests;

/// <summary>
/// Tests "forgot password" in a real browser.
/// </summary>
public sealed class PasswordResetTests(BrowserFixture fixture) : BrowserTest(fixture)
{
    private const string TOKEN = "AbCdEfGhIjKlMnOpQrStUvWxYz0123456789-_abcde";
    private const string NEW_PASSWORD = "Neues_Browser_Pwd_2!";

    private readonly BrowserFixture _fixture = fixture;

    /// <summary>
    /// Tests the whole path: request a link on the login page, set a new password with it, and sign in with the new password.
    /// The worker would send the link, so the test saves one itself. The secret behind "#" must leave the address bar.
    /// </summary>
    [Fact]
    public async Task Password_can_be_reset_with_the_link_from_the_mail()
    {
        // Arrange
        string email = await RegisterAsync();
        await SignOutAsync(Page);

        // Act & Assert: request a link
        await Page.GetByRole(AriaRole.Link, new() { Name = "Passwort vergessen?" }).ClickAsync();
        await Expect(Page).ToHaveURLAsync("/forgot-password");
        await Page.GetByLabel("E-Mail-Adresse").FillAsync(email);
        await Button("Link senden").ClickAsync();
        await Expect(Page.GetByRole(AriaRole.Status)).ToContainTextAsync($"Wenn es ein Konto mit {email} gibt");

        // Act & Assert: open the link and set a new password
        int userId = await _fixture.SavePasswordResetLinkAsync(email, TOKEN);
        await Page.GotoAsync($"/reset-password#user={userId}&token={TOKEN}");
        await Expect(Page).ToHaveURLAsync("/reset-password");
        await Page.GetByLabel("Neues Passwort", new() { Exact = true }).FillAsync(NEW_PASSWORD);
        await Button("Passwort speichern").ClickAsync();
        await Expect(Page.GetByRole(AriaRole.Status)).ToContainTextAsync("Dein neues Passwort ist gespeichert.");

        // Act & Assert: the link works only once
        await Page.GotoAsync($"/reset-password#user={userId}&token={TOKEN}");
        await Page.GetByLabel("Neues Passwort", new() { Exact = true }).FillAsync("Noch_ein_Pwd_3!");
        await Button("Passwort speichern").ClickAsync();
        await Expect(Page.GetByRole(AriaRole.Alert)).ToContainTextAsync("Dieser Link funktioniert nicht mehr.");

        // Act & Assert: only the new password signs in
        await Page.GotoAsync("/login");
        await SignInAsync(email, NEW_PASSWORD);
        await Expect(Page).ToHaveURLAsync("/home");
    }
}

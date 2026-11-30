using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace Hermes.BrowserTests;

/// <summary>
/// Tests signing in and out in a real browser.
/// </summary>
public sealed class SessionTests(BrowserFixture fixture) : BrowserTest(fixture)
{
    /// <summary>
    /// Tests the path of a new user. The session also continues after reloading the page (F21), but scripts cannot read any
    /// tokens (F5). After signing out, protected pages lead to the login page.
    /// </summary>
    [Fact]
    public async Task User_can_register_reload_the_page_and_sign_out()
    {
        // Act & Assert: register and reload the page
        await RegisterAsync();
        ILocator greeting = Page.GetByText("Willkommen Erika.");
        await Expect(greeting).ToBeVisibleAsync();
        await Page.ReloadAsync();
        await Expect(greeting).ToBeVisibleAsync();
        Assert.Equal("", await Page.EvaluateAsync<string>("document.cookie"));
        Assert.DoesNotContain("eyJ", await Page.EvaluateAsync<string>("JSON.stringify([{...localStorage}, {...sessionStorage}])"));

        // Act & Assert: sign out and open a protected page
        await SignOutAsync(Page);
        await Page.GotoAsync("/user-settings");
        await Expect(Page).ToHaveURLAsync("/login");
    }

    /// <summary>
    /// Tests that users learn why they could not sign in, and can try again.
    /// </summary>
    [Fact]
    public async Task Wrong_password_shows_a_message()
    {
        // Arrange
        string email = await RegisterAsync();
        await SignOutAsync(Page);

        // Act & Assert: wrong password
        await SignInAsync(email, "Wrong_Password_1!");
        await Expect(Page.GetByRole(AriaRole.Alert)).ToHaveTextAsync("E-Mail-Adresse oder Passwort ist falsch.");

        // Act & Assert: correct password
        await SignInAsync(email, PASSWORD);
        await Expect(Page).ToHaveURLAsync("/home");
    }

    /// <summary>
    /// Tests that another tab does not keep showing data after the user has signed out (F4, F13).
    /// </summary>
    [Fact]
    public async Task Other_tabs_notice_that_the_user_has_signed_out()
    {
        // Arrange
        string email = await RegisterAsync();
        await Page.GotoAsync("/user-settings");
        await Expect(Page.GetByLabel("E-Mail", new() { Exact = true })).ToHaveValueAsync(email);

        // Act
        IPage otherTab = await Browser.NewPageAsync();
        await otherTab.GotoAsync("/home");
        await SignOutAsync(otherTab);

        // For Playwright, all tabs are always active, so this replaces returning to the first one.
        await Page.EvaluateAsync("window.dispatchEvent(new Event('focus'))");

        // Assert
        await Expect(Page).ToHaveURLAsync("/login");
    }
}

using System.Text.RegularExpressions;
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
        await Expect(Page).ToHaveURLAsync("/login?returnUrl=%2Fuser-settings");
    }

    /// <summary>
    /// Tests that the login page appears only once after signing out (F15). It used to appear twice, so text that was
    /// entered in between was lost.
    /// </summary>
    [Fact]
    public async Task Signing_out_opens_the_login_page_only_once()
    {
        // Arrange
        await RegisterAsync();
        List<string> pages = [];
        Page.FrameNavigated += (_, frame) => pages.Add(new Uri(frame.Url).PathAndQuery);

        // Act
        await SignOutAsync(Page);

        // Assert
        Assert.Equal(["/login"], pages);
    }

    /// <summary>
    /// Tests that users get to the page they wanted to open after signing in (F15), e.g. from a link in a mail.
    /// </summary>
    [Fact]
    public async Task Signing_in_opens_the_requested_page()
    {
        // Arrange
        string email = await RegisterAsync();
        await SignOutAsync(Page);

        // Act
        await Page.GotoAsync("/news-settings/new");
        await SignInAsync(email, PASSWORD);

        // Assert
        await Expect(Page).ToHaveURLAsync("/news-settings/new");
        await Expect(Button("News-Konfiguration speichern")).ToBeVisibleAsync();
    }

    /// <summary>
    /// Tests that links to the login page never lead to another website (F15), also for users who are already signed in.
    /// Browsers treat backslashes like slashes and ignore tabs, but .NET does not. So only a real browser can prove this.
    /// </summary>
    [Fact]
    public async Task Links_to_the_login_page_never_lead_to_another_website()
    {
        // Arrange
        await RegisterAsync();
        string website = new Uri(Page.Url).GetLeftPart(UriPartial.Authority) + "/";
        string[] returnUrls =
        [
            "https://attacker.test", "//attacker.test", "\\\\attacker.test", "/\\attacker.test", "/\t/attacker.test",
            "/.//attacker.test", "javascript:location='https://attacker.test'"
        ];

        foreach (string returnUrl in returnUrls)
        {
            // Act
            await Page.GotoAsync($"/login?returnUrl={Uri.EscapeDataString(returnUrl)}");
            await Expect(Page).Not.ToHaveURLAsync(new Regex("/login"));

            // Assert
            Assert.StartsWith(website, Page.Url);
        }
    }

    /// <summary>
    /// Tests that the requested page opens on its own after a short failure (F25), e.g. because the network has changed. If
    /// only the first request failed, the app used to change between this page and the login page until the browser stopped
    /// it. If it takes longer, a hint appears instead of the login page.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Requested_page_opens_after_a_failure(bool takesLonger)
    {
        // Arrange
        string email = await RegisterAsync();
        bool isWorking = false;
        await Page.RouteAsync("**/session", async route =>
        {
            if (isWorking)
            {
                await route.ContinueAsync();
                return;
            }

            isWorking = !takesLonger;
            await route.AbortAsync();
        });

        // Act
        await Page.GotoAsync("/user-settings");
        if (takesLonger)
        {
            await Expect(Page.GetByText("Verbindung zu Hermes wird hergestellt …")).ToBeVisibleAsync();
            isWorking = true;
        }

        // Assert
        await Expect(Page.GetByLabel("E-Mail", new() { Exact = true })).ToHaveValueAsync(email);
        await Expect(Page).ToHaveURLAsync("/user-settings");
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

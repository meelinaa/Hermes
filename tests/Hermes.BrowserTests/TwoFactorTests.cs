using Hermes.Domain.Services;
using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace Hermes.BrowserTests;

/// <summary>
/// Tests two-factor sign-in with an authenticator app in a real browser.
/// </summary>
public sealed class TwoFactorTests(BrowserFixture fixture) : BrowserTest(fixture)
{
    /// <summary>
    /// The whole way: turn it on in the profile, sign out, and sign in with the password and a code. The page asks for the
    /// code only after the password was right, and moves the keyboard focus to the new field. A recovery code works once.
    /// </summary>
    [Fact]
    public async Task Sign_in_needs_a_code_after_turning_it_on()
    {
        // Arrange
        string email = await RegisterAsync();
        (byte[] secret, long timeStep, string[] recoveryCodes) = await TurnOnTwoFactorAsync();
        Assert.Equal(10, recoveryCodes.Length);
        await Button("Ich habe sie gespeichert").ClickAsync();
        await Expect(Page.GetByTestId("authenticator-status")).ToContainTextAsync("Du hast noch 10 Wiederherstellungscodes");
        await SignOutAsync(Page);

        // Act & Assert: the code of the next period
        await SignInAsync(email, PASSWORD);
        await Expect(Page.Locator("#login-code")).ToBeFocusedAsync();
        await Page.Locator("#login-code").FillAsync(Totp.ComputeCode(secret, timeStep));
        await Button("Anmelden").ClickAsync();
        await Expect(Page.GetByRole(AriaRole.Alert)).ToContainTextAsync("Der Code stimmt nicht, ist abgelaufen oder wurde schon verwendet.");
        await Page.Locator("#login-code").FillAsync(Totp.ComputeCode(secret, timeStep + 1));
        await Button("Anmelden").ClickAsync();
        await Expect(Page).ToHaveURLAsync("/home");

        // Act & Assert: a recovery code, once
        await SignOutAsync(Page);
        await SignInAsync(email, PASSWORD);
        await Page.Locator("#login-code").FillAsync(recoveryCodes[0]);
        await Button("Anmelden").ClickAsync();
        await Expect(Page).ToHaveURLAsync("/home");
        await Page.GotoAsync("/user-settings");
        await Expect(Page.GetByTestId("authenticator-status")).ToContainTextAsync("Du hast noch 9 Wiederherstellungscodes");
    }

    /// <summary>
    /// After going back from the code, the password field has the focus and is empty, so another account can sign in.
    /// </summary>
    [Fact]
    public async Task Code_step_can_go_back_to_the_password()
    {
        string email = await RegisterAsync();
        await TurnOnTwoFactorAsync();
        await SignOutAsync(Page);
        await SignInAsync(email, PASSWORD);

        await Button("Andere E-Mail-Adresse oder anderes Passwort").ClickAsync();

        await Expect(Page.GetByLabel("Passwort", new() { Exact = true })).ToBeFocusedAsync();
        await Expect(Page.GetByLabel("Passwort", new() { Exact = true })).ToHaveValueAsync(string.Empty);
        await Expect(Page.GetByLabel("E-Mail-Adresse")).ToHaveValueAsync(email);
    }
}

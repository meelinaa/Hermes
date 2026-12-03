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
        await _fixture.SaveVerificationCodeAsync(await RegisterAsync(), "123456");
        await Page.GotoAsync("/user-settings");
        await Expect(Page.GetByText("Nicht verifiziert", new() { Exact = true })).ToBeVisibleAsync();
        await Button("E-Mail verifizieren").ClickAsync();
        ILocator dialog = Page.GetByRole(AriaRole.Dialog, new() { Name = "E-Mail-Adresse verifizieren" });
        ILocator code = dialog.GetByLabel("Code");

        // Act & Assert: wrong code
        await code.FillAsync("654321");
        await Button("Bestätigen").ClickAsync();
        await Expect(dialog.GetByRole(AriaRole.Alert)).ToBeVisibleAsync();

        // Act & Assert: correct code
        await code.FillAsync("123 456");
        await Button("Bestätigen").ClickAsync();
        await Expect(dialog).ToBeHiddenAsync();
        await Expect(Page.GetByText("Verifiziert", new() { Exact = true })).ToBeVisibleAsync();
    }

    /// <summary>
    /// Tests that registering stores the time zone of the browser (Berlin in these tests), and that the profile can change it.
    /// A real browser is needed, because only there .NET knows the IANA name of the local time zone.
    /// </summary>
    [Fact]
    public async Task Time_zone_comes_from_the_browser_and_can_be_changed()
    {
        // Arrange
        await RegisterAsync();
        await Page.GotoAsync("/user-settings");
        ILocator timeZone = Page.GetByRole(AriaRole.Combobox, new() { Name = "Zeitzone" });
        await Expect(timeZone).ToHaveValueAsync("Europe/Berlin");

        // Act
        await timeZone.SelectOptionAsync("America/New_York");
        await Button("Zeitzone speichern").ClickAsync();

        // Assert
        await Expect(Page.GetByRole(AriaRole.Region, new() { Name = "Zeitzone" }).GetByRole(AriaRole.Status))
            .ToHaveTextAsync("Gespeichert. Deine Newsletter kommen jetzt zu ihren Uhrzeiten in America/New_York.");
        await Page.ReloadAsync();
        await Expect(timeZone).ToHaveValueAsync("America/New_York");
        await Expect(Page.GetByText("Dein Browser ist in der Zeitzone Europe/Berlin.")).ToBeVisibleAsync();
    }

    /// <summary>
    /// Tests that the profile shows why it could not be loaded, and that users can try again.
    /// </summary>
    [Fact]
    public async Task Profile_can_be_loaded_again_after_an_error()
    {
        // Arrange
        string email = await RegisterAsync();

        // Act
        await OpenAfterErrorAsync("/user-settings");

        // Assert
        await Expect(Page.GetByLabel("E-Mail", new() { Exact = true })).ToHaveValueAsync(email);
    }

    /// <summary>
    /// Tests that the email address can only be changed with the password (M27). It is needed to sign in, so somebody else,
    /// e.g. at an unlocked computer, could otherwise lock the user out.
    /// </summary>
    [Fact]
    public async Task Address_can_only_be_changed_with_the_password()
    {
        // Arrange
        string oldEmail = await RegisterAsync();
        string newEmail = $"new-{oldEmail}";
        await Page.GotoAsync("/user-settings");
        ILocator email = Page.GetByLabel("E-Mail", new() { Exact = true });
        await Expect(email).ToHaveValueAsync(oldEmail);
        ILocator password = Page.GetByLabel("Aktuelles Passwort");
        ILocator error = Page.GetByRole(AriaRole.Alert);

        // Act & Assert: no password
        await email.FillAsync(newEmail);
        await Button("Profil aktualisieren").ClickAsync();
        await Expect(error).ToHaveTextAsync("Gib dein aktuelles Passwort ein, um deine E-Mail-Adresse oder dein Passwort zu ändern.");

        // Act & Assert: wrong password. The field is read-only until it is used, so the browser cannot fill it in.
        await password.ClickAsync();
        await password.FillAsync("Wrong_Password_1!");
        await Button("Profil aktualisieren").ClickAsync();
        await Expect(error).ToHaveTextAsync("Das Passwort ist falsch.");

        // Act & Assert: correct password
        await password.FillAsync(PASSWORD);
        await Button("Profil aktualisieren").ClickAsync();
        await Expect(Page.GetByText("Profil erfolgreich gespeichert.")).ToBeVisibleAsync();
        await SignOutAsync(Page);
        await SignInAsync(newEmail, PASSWORD);
        await Expect(Page).ToHaveURLAsync("/home");
    }

    /// <summary>
    /// Tests that the account can only be deleted with the password (F12).
    /// </summary>
    [Fact]
    public async Task Account_can_only_be_deleted_with_the_password()
    {
        // Arrange
        string email = await RegisterAsync();
        await Page.GotoAsync("/user-settings");
        await Button("Benutzer löschen").ClickAsync();
        ILocator dialog = Page.GetByRole(AriaRole.Dialog, new() { Name = "Benutzerkonto löschen" });
        ILocator password = dialog.GetByLabel("Passwort", new() { Exact = true });

        // Act & Assert: wrong password, entered right away without clicking on the field
        await Expect(password).ToBeFocusedAsync();
        await Page.Keyboard.TypeAsync("Wrong_Password_1!");
        await Page.Keyboard.PressAsync("Enter");
        await Expect(dialog.GetByRole(AriaRole.Alert)).ToHaveTextAsync("Das Passwort ist falsch.");

        // Act & Assert: correct password
        await password.FillAsync(PASSWORD);
        await Button("Endgültig löschen").ClickAsync();
        await Expect(Page).ToHaveURLAsync("/login");
        await SignInAsync(email, PASSWORD);
        await Expect(Page.GetByRole(AriaRole.Alert)).ToHaveTextAsync("E-Mail-Adresse oder Passwort ist falsch.");
    }

    /// <summary>
    /// Tests that dialogs can be used with the keyboard (A11Y-4): the focus stays inside, Escape closes them, and the focus
    /// then returns to where it was. Afterwards, they can be opened again. All dialogs use the same component.
    /// </summary>
    [Fact]
    public async Task Dialogs_can_be_used_with_the_keyboard()
    {
        // Arrange
        await RegisterAsync();
        await Page.GotoAsync("/user-settings");
        ILocator open = Button("Benutzer löschen");
        await open.FocusAsync();
        await Page.Keyboard.PressAsync("Enter");
        ILocator dialog = Page.GetByRole(AriaRole.Dialog);
        await Expect(dialog).ToBeVisibleAsync();

        // Act & Assert: the focus stays inside. Between the last and the first element, browsers focus their own interface,
        // so the body counts as focused.
        for (int i = 0; i < 8; i++)
        {
            await Page.Keyboard.PressAsync("Tab");
            Assert.True(await Page.EvaluateAsync<bool>("document.activeElement === document.body || !!document.activeElement.closest('[role=dialog], dialog')"));
        }

        // Act & Assert: Escape
        await Page.Keyboard.PressAsync("Escape");
        await Expect(dialog).ToBeHiddenAsync();
        await Expect(open).ToBeFocusedAsync();

        // Act & Assert: open it again, as soon as the app knows that it was closed
        await Expect(Page.GetByText("Benutzerkonto löschen")).ToHaveCountAsync(0);
        await Page.Keyboard.PressAsync("Enter");
        await Expect(dialog.GetByLabel("Passwort", new() { Exact = true })).ToBeFocusedAsync();
    }
}

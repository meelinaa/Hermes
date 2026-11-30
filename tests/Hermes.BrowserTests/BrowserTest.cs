using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace Hermes.BrowserTests;

/// <summary>
/// Shares the servers and the browser between all tests.
/// </summary>
[CollectionDefinition(nameof(BrowserCollection))]
public sealed class BrowserCollection : ICollectionFixture<BrowserFixture>
{
}

/// <summary>
/// A test that starts as a new visitor. The tests find elements by their labels and roles, like users and screen readers.
/// </summary>
[Trait("Integration", "Docker")]
[Collection(nameof(BrowserCollection))]
public abstract class BrowserTest(BrowserFixture fixture) : IAsyncLifetime
{
    protected const string PASSWORD = "Browser_Test_Pwd_1!";

    /// <summary>The browser with all tabs of this visitor.</summary>
    protected IBrowserContext Browser { get; private set; } = null!;

    /// <summary>The first tab.</summary>
    protected IPage Page { get; private set; } = null!;

    public async Task InitializeAsync()
    {
        Browser = await fixture.OpenBrowserAsync();
        Page = await Browser.NewPageAsync();
    }

    public Task DisposeAsync() => Browser.CloseAsync();

    /// <summary>
    /// Registers a new user with the form, which also signs them in.
    /// </summary>
    /// <returns>The email address.</returns>
    protected async Task<string> RegisterAsync()
    {
        string email = $"{Guid.NewGuid():N}@example.test";
        await Page.GotoAsync("/register");
        await Page.GetByLabel("Name").FillAsync("Erika");
        await Page.GetByLabel("E-Mail").FillAsync(email);
        await Page.GetByLabel("Passwort", new() { Exact = true }).FillAsync(PASSWORD);
        await Button("Registrieren").ClickAsync();
        await Expect(Page).ToHaveURLAsync("/home");
        return email;
    }

    protected async Task SignInAsync(string email, string password)
    {
        await Page.GetByLabel("E-Mail-Adresse").FillAsync(email);
        await Page.GetByLabel("Passwort", new() { Exact = true }).FillAsync(password);
        await Button("Anmelden").ClickAsync();
    }

    /// <summary>
    /// Signs out and waits until the app has restarted. It does this so that no data of the user remains (F13). Opening
    /// another page of the app does not trigger this event.
    /// </summary>
    protected static async Task SignOutAsync(IPage page)
    {
        TaskCompletionSource restart = new(TaskCreationOptions.RunContinuationsAsynchronously);
        page.Load += (_, _) => restart.TrySetResult();
        await Button(page, "Abmelden").ClickAsync();
        await restart.Task.WaitAsync(TimeSpan.FromSeconds(30));
        await Expect(page).ToHaveURLAsync("/login");
    }

    protected ILocator Button(string name) => Button(Page, name);

    protected static ILocator Button(IPage page, string name) => page.GetByRole(AriaRole.Button, new() { Name = name, Exact = true });
}

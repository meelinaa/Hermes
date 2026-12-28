namespace Hermes.BrowserTests.Infrastructure;

/// <summary>
/// A test that starts as a new visitor. The tests find elements by their labels and roles, like users and screen readers.
/// </summary>
[Trait("Integration", "Docker")]
[Collection(nameof(BrowserCollection))]
public abstract class BrowserTest(BrowserFixture fixture, string language = "de-DE") : IAsyncLifetime
{
    protected const string PASSWORD = "Browser_Test_Pwd_1!";

    /// <summary>The address pattern of all requests to the API, e.g. to make them fail.</summary>
    protected const string API = "**/api/**";

    private const string ARTICLES =
        """
        [
          { "title": "Neue Züge", "description": "Sie sind schneller.", "category": ["Science"], "link": "https://news.test/1", "isDemo": false,
            "imageUrl": "https://news.test/missing.jpg" },
          { "title": "Demo: Klima", "description": "Das ist erfunden.", "category": ["technology"], "link": null, "isDemo": true }
        ]
        """;

    private const string PREVIEW =
        """
        { "subject": "Hermes Newsletter (#1) — 07.12.2026", "articles": [
            { "category": "science", "title": "Neue Züge", "content": "Sie sind schneller.", "url": "https://news.test/1", "imageUrl": "" },
            { "category": "Demo", "title": "Demo: Klima", "content": "Das ist erfunden.", "url": "", "imageUrl": "" }
          ] }
        """;

    /// <summary>The browser with all tabs of this visitor.</summary>
    protected IBrowserContext Browser { get; private set; } = null!;

    /// <summary>The first tab.</summary>
    protected IPage Page { get; private set; } = null!;

    public async Task InitializeAsync()
    {
        Browser = await fixture.OpenBrowserAsync(language);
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
    /// Signs out on the profile page and waits until the app has restarted. It does this so that no data of the user remains.
    /// Opening another page of the app does not trigger this event.
    /// </summary>
    protected static async Task SignOutAsync(IPage page)
    {
        TaskCompletionSource restart = new(TaskCreationOptions.RunContinuationsAsynchronously);
        page.Load += (_, _) => restart.TrySetResult();
        if (!page.Url.EndsWith("/user-settings", StringComparison.Ordinal))
        {
            await OpenMenuIfFoldedAsync(page);
            await page.GetByLabel("Hauptmenü").GetByRole(AriaRole.Link, new() { Name = "Benutzer" }).ClickAsync();
        }

        await Button(page, "Abmelden").ClickAsync();
        await restart.Task.WaitAsync(TimeSpan.FromSeconds(30));
        await Expect(page).ToHaveURLAsync("/login");
    }

    /// <summary>
    /// Searches in the feed, and shows an article with a link and a made-up one. The image of the first one does not exist.
    /// These tests have no source for news, so this replaces the answer of the API.
    /// </summary>
    protected async Task SearchInFeedAsync()
    {
        await Page.RouteAsync("**/api/v1/news/preview", route => route.FulfillAsync(new() { ContentType = "application/json", Body = ARTICLES }));
        await Page.GotoAsync("/feed");
        await Page.GetByLabel("Suchbegriffe").FillAsync("Klima");
        await Button("Aktualisieren").ClickAsync();
        await Expect(Page.GetByRole(AriaRole.Article)).ToHaveCountAsync(2);
    }

    /// <summary>
    /// Replaces the answer of the API for the preview of a newsletter. These tests have no source for news.
    /// </summary>
    protected Task FakeNewsletterPreviewAsync()
    {
        return Page.RouteAsync("**/newsletter-subscriptions/*/preview", route => route.FulfillAsync(new() { ContentType = "application/json", Body = PREVIEW }));
    }

    /// <summary>
    /// Opens a page while the API cannot be reached, which must show an error. Then loads its data again.
    /// </summary>
    protected async Task OpenAfterErrorAsync(string path)
    {
        await Page.RouteAsync(API, route => route.AbortAsync());
        await Page.GotoAsync(path);
        await Expect(Page.GetByRole(AriaRole.Alert)).ToContainTextAsync("Hermes ist gerade nicht erreichbar.");
        await Page.UnrouteAsync(API);
        await Button("Erneut versuchen").ClickAsync();
    }

    protected ILocator Button(string name) => Button(Page, name);

    /// <summary>
    /// Turns on two-factor sign-in in the profile, like a user with an authenticator app: it reads the key that the page
    /// shows for typing it in and computes the code of the current period.
    /// </summary>
    /// <returns>The secret of the app, the period of the code that turned it on, and the recovery codes.</returns>
    protected async Task<(byte[] Secret, long TimeStep, string[] RecoveryCodes)> TurnOnTwoFactorAsync()
    {
        await Page.GotoAsync("/user-settings");
        await Button("Einrichten").ClickAsync();
        await Expect(Page.Locator("#authenticator-password")).ToBeFocusedAsync();
        await Page.Locator("#authenticator-password").FillAsync(PASSWORD);
        await Button("Weiter").ClickAsync();
        await Expect(Page.GetByAltText("QR-Code für deine Authenticator-App")).ToBeVisibleAsync();
        await Expect(Page.Locator("#authenticator-code")).ToBeFocusedAsync();

        string key = (await Page.GetByTestId("authenticator-secret").InnerTextAsync()).Replace(" ", "", StringComparison.Ordinal);
        byte[] secret = DecodeBase32(key);
        long timeStep = Hermes.Domain.Services.Totp.GetTimeStep(DateTime.UtcNow);
        await Page.Locator("#authenticator-code").FillAsync(Hermes.Domain.Services.Totp.ComputeCode(secret, timeStep));
        await Button("Einschalten").ClickAsync();
        await Expect(Page.GetByRole(AriaRole.Status).Filter(new() { HasText = "Die Zwei-Faktor-Anmeldung ist eingeschaltet." })).ToBeVisibleAsync();
        string[] recoveryCodes = [.. await Page.Locator(".authenticator-codes li").AllInnerTextsAsync()];
        return (secret, timeStep, recoveryCodes);
    }

    /// <summary>Decodes the key like an authenticator app (Base32 without "=").</summary>
    private static byte[] DecodeBase32(string text)
    {
        List<byte> bytes = [];
        int buffer = 0;
        int bits = 0;
        foreach (char character in text)
        {
            buffer = (buffer << 5) | Hermes.Domain.Services.Base32.ALPHABET.IndexOf(character, StringComparison.Ordinal);
            bits += 5;
            if (bits >= 8)
            {
                bits -= 8;
                bytes.Add((byte)(buffer >> bits));
            }
        }

        return [.. bytes];
    }

    /// <summary>
    /// On small screens, the links of the navigation are behind the burger button. Opens it there, so they can be used.
    /// </summary>
    protected static async Task OpenMenuIfFoldedAsync(IPage page)
    {
        ILocator burger = Button(page, "Menü öffnen");
        if (await burger.IsVisibleAsync())
            await burger.ClickAsync();
    }

    protected static ILocator Button(IPage page, string name) => page.GetByRole(AriaRole.Button, new() { Name = name, Exact = true });
}

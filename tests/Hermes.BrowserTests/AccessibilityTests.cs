namespace Hermes.BrowserTests;

/// <summary>
/// Checks all pages and dialogs in both designs with axe (https://github.com/dequelabs/axe-core), which finds many problems
/// for people with disabilities.
/// </summary>
public sealed class AccessibilityTests(BrowserFixture fixture) : BrowserTest(fixture)
{
    /// <summary>The rules for WCAG 2.2 (levels A and AA) that can be checked automatically, and best practices.</summary>
    private static readonly AxeRunOptions _rules = new()
    {
        RunOnly = new RunOnlyOptions
        {
            Type = "tag",
            Values = ["wcag2a", "wcag2aa", "wcag21a", "wcag21aa", "wcag22aa", "best-practice"]
        }
    };

    /// <summary>Ignores the large vertical texts on the home page, because they are only decoration.</summary>
    private static readonly AxeRunContext _context = new() { Exclude = [new AxeSelector(".poster-home__rail")] };

    private readonly BrowserFixture _fixture = fixture;
    private readonly List<string> _problems = [];

    /// <summary>
    /// Tests the pages for visitors, including the errors.
    /// </summary>
    [Theory]
    [InlineData(ColorScheme.Light)]
    [InlineData(ColorScheme.Dark)]
    public async Task Pages_for_visitors_are_accessible(ColorScheme design)
    {
        await Page.EmulateMediaAsync(new PageEmulateMediaOptions { ColorScheme = design });

        await Page.GotoAsync("/login");
        await Button("Anmelden").ClickAsync();
        await Expect(Page.GetByRole(AriaRole.Alert)).ToContainTextAsync("Bitte gib deine E-Mail-Adresse");
        await CheckAsync("login");

        await Page.GotoAsync("/register");
        await Page.GetByLabel("E-Mail").FillAsync("wrong");
        await Page.GetByLabel("Passwort", new() { Exact = true }).FillAsync("Abc");
        await Expect(Page.GetByText("Bitte eine gültige E-Mail-Adresse eingeben.")).ToBeVisibleAsync();
        await CheckAsync("registration");

        await Page.GotoAsync("/forgot-password");
        await Button("Link senden").ClickAsync();
        await Expect(Page.GetByRole(AriaRole.Alert)).ToContainTextAsync("Bitte gib die E-Mail-Adresse deines Kontos ein.");
        await CheckAsync("forgot password");

        await Page.GotoAsync("/reset-password#user=1&token=" + new string('a', 43));
        await Page.GetByLabel("Neues Passwort", new() { Exact = true }).FillAsync("Abc");
        await CheckAsync("new password");

        await Page.GotoAsync("/reset-password");
        await Expect(Page.GetByRole(AriaRole.Alert)).ToContainTextAsync("Dieser Link ist unvollständig.");
        await CheckAsync("incomplete link");

        Assert.True(_problems.Count == 0, string.Join(Environment.NewLine, _problems));
    }

    /// <summary>
    /// Tests two-factor sign-in: the setup with the QR code, the recovery codes, and the code when signing in.
    /// </summary>
    [Theory]
    [InlineData(ColorScheme.Light)]
    [InlineData(ColorScheme.Dark)]
    public async Task Two_factor_sign_in_is_accessible(ColorScheme design)
    {
        await Page.EmulateMediaAsync(new PageEmulateMediaOptions { ColorScheme = design });
        string email = await RegisterAsync();

        await OpenAsync("/user-settings", "Profil & Sicherheit");
        await Button("Einrichten").ClickAsync();
        await Page.Locator("#authenticator-password").FillAsync(PASSWORD);
        await Button("Weiter").ClickAsync();
        await Expect(Page.GetByAltText("QR-Code für deine Authenticator-App")).ToBeVisibleAsync();
        await CheckAsync("setup of two-factor sign-in");
        await Button("Abbrechen").ClickAsync();

        await TurnOnTwoFactorAsync();
        await CheckAsync("recovery codes");

        await SignOutAsync(Page);
        await SignInAsync(email, PASSWORD);
        await Expect(Page.Locator("#login-code")).ToBeVisibleAsync();
        await CheckAsync("code for signing in");

        Assert.True(_problems.Count == 0, string.Join(Environment.NewLine, _problems));
    }

    /// <summary>
    /// Tests the pages for users, including their dialogs, filters, and errors.
    /// </summary>
    [Theory]
    [InlineData(ColorScheme.Light)]
    [InlineData(ColorScheme.Dark)]
    public async Task Pages_for_users_are_accessible(ColorScheme design)
    {
        await Page.EmulateMediaAsync(new PageEmulateMediaOptions { ColorScheme = design });
        string email = await RegisterAsync();
        await CheckAsync("home");

        await OpenAsync("/user-settings", "Profil & Sicherheit");
        await Expect(Page.GetByLabel("E-Mail", new() { Exact = true })).ToHaveValueAsync(email);
        await CheckAsync("profile");
        await Button("E-Mail verifizieren").ClickAsync();
        await Expect(Page.GetByRole(AriaRole.Dialog)).ToContainTextAsync("Neuer Code in");
        await Page.GetByLabel("Code").FillAsync("000000");
        await Button("Bestätigen").ClickAsync();
        await Expect(Page.GetByText("Der Code ist falsch")).ToBeVisibleAsync();
        await CheckAsync("dialog for verifying the address");
        await Page.Keyboard.PressAsync("Escape");
        await Button("Benutzer löschen").ClickAsync();
        await CheckAsync("dialog for deleting the account");
        await Page.Keyboard.PressAsync("Escape");

        await OpenAsync("/news-settings", "News");
        await Expect(Page.GetByText("Noch keine News-Konfiguration.")).ToBeVisibleAsync();
        await CheckAsync("no newsletters");

        await _fixture.VerifyEmailAsync(email);
        await Page.GetByRole(AriaRole.Link, new() { Name = "Neue News-Einstellung" }).ClickAsync();
        await Button("News-Konfiguration speichern").ClickAsync();
        await Expect(Page.GetByText("Wähle mindestens einen Sende-Tag aus.")).ToBeVisibleAsync();
        await CheckAsync("newsletter form");
        await Page.GetByLabel("Schlagworte").FillAsync("Klima");
        await Page.GetByRole(AriaRole.Link, new() { Name = "Zurück zur Übersicht" }).ClickAsync();
        await CheckAsync("dialog for unsaved changes");
        await Page.Keyboard.PressAsync("Escape");
        await Button("Mo").ClickAsync();
        await Expect(Page.GetByRole(AriaRole.Button, new() { Name = "Mo", Exact = true, Pressed = true })).ToBeVisibleAsync();
        await Button("News-Konfiguration speichern").ClickAsync();
        await Expect(Page.GetByRole(AriaRole.Heading, new() { Name = "Klima" })).ToBeVisibleAsync();
        await Button("Filter anzeigen").ClickAsync();
        await Expect(Page.GetByRole(AriaRole.Button, new() { Name = "Filter ausblenden", Expanded = true })).ToBeVisibleAsync();
        await CheckAsync("newsletters");
        await Button("„Klima“ löschen").ClickAsync();
        await CheckAsync("dialog for deleting a newsletter");
        await Page.Keyboard.PressAsync("Escape");

        await OpenAsync("/home", "Willkommen Erika.");
        await Expect(Page.Locator(".newsletter-poster__link")).ToHaveCountAsync(1);
        await CheckAsync("home with a poster");
        await _fixture.AddDeliveryAsync(email, new DateTime(2026, 11, 30, 7, 0, 0, DateTimeKind.Utc), sent: true);
        await _fixture.AddDeliveryAsync(email, new DateTime(2026, 12, 7, 7, 0, 0, DateTimeKind.Utc), sent: false);
        await FakeNewsletterPreviewAsync();
        await Page.Locator(".newsletter-poster__link").ClickAsync();
        await Expect(Page.Locator(".nl-history__item")).ToHaveCountAsync(2);
        await Button("Vorschau laden").ClickAsync();
        await Expect(Page.Locator(".nl-preview__item")).ToHaveCountAsync(2);
        await CheckAsync("newsletter with preview and deliveries");
        await OpenAsync("/home", "Willkommen Erika.");
        await Page.SetViewportSizeAsync(390, 844);
        await Button("Menü öffnen").ClickAsync();
        await CheckAsync("open menu on a phone");
        await Page.Keyboard.PressAsync("Escape");
        await Page.SetViewportSizeAsync(1280, 720);

        await OpenAsync("/feed", "Live News Feed");
        await CheckAsync("feed");
        await Page.GetByText("Alle Kategorien").ClickAsync();
        await CheckAsync("feed with open filter");
        await Page.Keyboard.PressAsync("Escape");
        await Button("Als E-Mail-Abonnement speichern").ClickAsync();
        await CheckAsync("dialog for saving a search");
        await Page.Keyboard.PressAsync("Escape");
        await SearchInFeedAsync();
        await CheckAsync("feed with articles");

        await OpenAsync("/unknown", "Seite nicht gefunden");
        await CheckAsync("unknown address");

        Assert.True(_problems.Count == 0, string.Join(Environment.NewLine, _problems));
    }

    private async Task OpenAsync(string path, string heading)
    {
        await Page.GotoAsync(path);
        await Expect(Page.GetByRole(AriaRole.Heading, new() { Name = heading })).ToBeVisibleAsync();
    }

    /// <summary>
    /// Collects the problems of all pages, so one test run shows them all. Each page needs exactly one main heading (A11Y-3).
    /// Messages disappear after some seconds, and their animation would change the contrast, so this skips all animations
    /// first. It also scrolls to the top. Otherwise, axe reports fields that are halfway below the links of the navigation,
    /// but users can scroll them. Then, the mouse is no longer over the button that was clicked last, which starts another
    /// animation, so the test moves it before. axe ignores empty ARIA attributes, although screen readers cannot use them (A11Y-13).
    /// </summary>
    private async Task CheckAsync(string page)
    {
        await Page.EvaluateAsync("window.scrollTo({ top: 0, behavior: 'instant' })");
        await Page.Mouse.MoveAsync(0, 0);
        await Page.EvaluateAsync("document.getAnimations().forEach(animation => { try { animation.finish(); } catch { animation.cancel(); } })");
        if (await Page.Locator("h1").CountAsync() is int headings and not 1)
            _problems.Add($"{page}: {headings} main headings instead of one");

        string[] emptyAttributes = await Page.EvaluateAsync<string[]>(
            """
            [...document.querySelectorAll("*")].flatMap(element => element.getAttributeNames()
                .filter(name => name.startsWith("aria-") && element.getAttribute(name) === "")
                .map(name => `${name} is empty: ${element.outerHTML.slice(0, 100)}`))
            """);
        _problems.AddRange(emptyAttributes.Select(problem => $"{page}: {problem}"));

        AxeResult result = await Page.RunAxe(_context, _rules);
        foreach (AxeResultItem violation in result.Violations)
        {
            foreach (AxeResultNode node in violation.Nodes)
                _problems.Add($"{page}: {violation.Id} {node.Target} {string.Join(' ', node.Any.Concat(node.All).Concat(node.None).Select(check => check.Message))}");
        }
    }
}

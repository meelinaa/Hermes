using System.Text.RegularExpressions;
using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace Hermes.BrowserTests;

/// <summary>
/// Tests managing newsletters in a real browser.
/// </summary>
public sealed class SubscriptionTests(BrowserFixture fixture) : BrowserTest(fixture)
{
    private readonly BrowserFixture _fixture = fixture;

    /// <summary>
    /// Tests that users can create a newsletter and turn it off. Both must still be there after reloading the page.
    /// </summary>
    [Fact]
    public async Task Newsletter_can_be_created_and_turned_off()
    {
        // Act & Assert: create
        ILocator title = await CreateNewsletterAsync();
        ILocator state = Page.GetByRole(AriaRole.Switch, new() { Name = "E-Mail-Versand für „Klima, Energie“" });
        await Expect(state).ToBeCheckedAsync();

        // Act & Assert: turn off
        await state.SetCheckedAsync(false, new() { Force = true });
        await Expect(Page.GetByText("deaktiviert")).ToBeVisibleAsync();
        await Page.ReloadAsync();
        await Expect(title).ToBeVisibleAsync();
        await Expect(state).Not.ToBeCheckedAsync();
    }

    /// <summary>
    /// Tests that users can create a newsletter on a phone (F27). The navigation used to hide the button for this, and
    /// scrolling did not help. Playwright only clicks on elements that nothing else covers.
    /// </summary>
    [Fact]
    public async Task Newsletter_can_be_created_on_a_phone()
    {
        await Page.SetViewportSizeAsync(360, 740);

        await CreateNewsletterAsync();
    }

    /// <summary>
    /// Tests that the switch shows its real state if turning off a newsletter fails (F16). Otherwise, users would believe
    /// that they get no more mails. The newsletters stay visible. While offline, an error used to replace the whole page.
    /// </summary>
    [Fact]
    public async Task Newsletter_stays_on_if_turning_it_off_fails()
    {
        // Arrange
        const string API = "**/api/**";
        ILocator title = await CreateNewsletterAsync();
        ILocator state = Page.GetByRole(AriaRole.Switch, new() { Name = "E-Mail-Versand für „Klima, Energie“" });
        await Page.RouteAsync(API, route => route.AbortAsync());

        // Act & Assert: offline
        await state.ClickAsync(new() { Force = true });
        await Expect(Page.GetByText("Hermes ist gerade nicht erreichbar.")).ToBeVisibleAsync();
        await Expect(title).ToBeVisibleAsync();
        await Expect(state).ToBeCheckedAsync();

        // Act & Assert: online again
        await Page.UnrouteAsync(API);
        await state.ClickAsync(new() { Force = true });
        await Expect(Page.GetByText("deaktiviert")).ToBeVisibleAsync();
        await Expect(state).Not.ToBeCheckedAsync();
    }

    /// <summary>
    /// Tests that messages do not cover the navigation (A11Y-6), and that users can scroll the end of the page above them.
    /// They used to cover the button for signing out. Closing one does not change the next one. Otherwise, screen readers
    /// would read it again.
    /// </summary>
    [Theory]
    [InlineData(1280, 720)]
    [InlineData(360, 740)]
    public async Task Messages_do_not_cover_the_navigation(int width, int height)
    {
        // Arrange: an error and another message. The keyboard also works if something covers the switch.
        const string API = "**/api/**";
        await Page.SetViewportSizeAsync(width, height);
        await CreateNewsletterAsync();
        ILocator state = Page.GetByRole(AriaRole.Switch, new() { Name = "E-Mail-Versand für „Klima, Energie“" });
        ILocator error = Page.Locator(".toast-item", new() { HasText = "Hermes ist gerade nicht erreichbar." });
        ILocator info = Page.Locator(".toast-item", new() { HasText = "deaktiviert" });
        await Page.RouteAsync(API, route => route.AbortAsync());
        await state.PressAsync("Space");
        await Expect(error).ToBeVisibleAsync();
        await Page.UnrouteAsync(API);
        await state.PressAsync("Space");
        await Expect(info).ToBeVisibleAsync();
        await info.EvaluateAsync("element => { window.infoMessage = element; }");

        // Act & Assert: only check whether clicking would be possible. On the phone, the burger button opens the links.
        await OpenMenuIfFoldedAsync(Page);
        await Page.GetByRole(AriaRole.Link, new() { Name = "Benutzer" }).ClickAsync(new() { Trial = true });
        await Button("Abmelden").ClickAsync(new() { Trial = true });
        await Page.GetByText("Seite 1 von 1").ClickAsync(new() { Trial = true });

        // Act & Assert: close the error
        await error.GetByRole(AriaRole.Button, new() { Name = "Benachrichtigung schließen" }).ClickAsync();
        await Expect(error).ToBeHiddenAsync();
        Assert.True(await Page.EvaluateAsync<bool>("window.infoMessage.isConnected && window.infoMessage.textContent.includes('deaktiviert')"));
    }

    /// <summary>
    /// Tests that the list and the form show why they could not be loaded, and that users can try again.
    /// </summary>
    [Fact]
    public async Task Newsletters_can_be_loaded_again_after_an_error()
    {
        // Arrange
        ILocator title = await CreateNewsletterAsync();

        // Act & Assert: list
        await OpenAfterErrorAsync("/news-settings");
        await Expect(title).ToBeVisibleAsync();

        // Act & Assert: form
        await OpenAfterErrorAsync((await EditLink.GetAttributeAsync("href"))!);
        await Expect(Keywords).ToHaveValueAsync("Klima, Energie");
    }

    /// <summary>
    /// Tests that newsletters are only deleted after the user has confirmed this (F12).
    /// </summary>
    [Fact]
    public async Task Newsletter_is_only_deleted_after_confirming()
    {
        // Arrange
        ILocator title = await CreateNewsletterAsync();
        ILocator delete = Button("„Klima, Energie“ löschen");
        ILocator dialog = Page.GetByRole(AriaRole.Dialog, new() { Name = "Newsletter löschen" });

        // Act & Assert: cancel
        await delete.ClickAsync();
        await Expect(dialog).ToContainTextAsync("„Klima, Energie“");
        await dialog.GetByRole(AriaRole.Button, new() { Name = "Abbrechen" }).ClickAsync();
        await Expect(dialog).ToBeHiddenAsync();
        await Page.ReloadAsync();
        await Expect(title).ToBeVisibleAsync();

        // Act & Assert: confirm
        await delete.ClickAsync();
        await dialog.GetByRole(AriaRole.Button, new() { Name = "Löschen", Exact = true }).ClickAsync();
        await Expect(title).ToBeHiddenAsync();
        await Page.ReloadAsync();
        await Expect(Page.GetByText("Noch keine News-Konfiguration.")).ToBeVisibleAsync();
    }

    /// <summary>
    /// Tests that reloading and going back work in the form (F17). It used to be part of the list's page. So reloading
    /// closed it, and going back left both. After saving a new newsletter, reloading opened another empty form.
    /// </summary>
    [Fact]
    public async Task Form_has_its_own_page()
    {
        // Act & Assert: the list opens after saving
        ILocator title = await CreateNewsletterAsync();
        await Expect(Page).ToHaveURLAsync("/news-settings");

        // Act & Assert: reload the form
        await EditLink.ClickAsync();
        await Expect(Keywords).ToHaveValueAsync("Klima, Energie");
        await Page.ReloadAsync();
        await Expect(Keywords).ToHaveValueAsync("Klima, Energie");

        // Act & Assert: go back
        await Page.EvaluateAsync("history.back()");
        await Expect(title).ToBeVisibleAsync();
        await Expect(Page).ToHaveURLAsync("/news-settings");
    }

    /// <summary>
    /// Tests that unsaved changes are only lost if the user wants this (F17), also when going back or reloading the page.
    /// They used to be lost without a question.
    /// </summary>
    [Fact]
    public async Task Unsaved_changes_are_only_lost_after_confirming()
    {
        // Arrange
        ILocator title = await CreateNewsletterAsync();
        await EditLink.ClickAsync();
        await Expect(Keywords).ToHaveValueAsync("Klima, Energie");
        await Keywords.FillAsync("Wetter");
        ILocator dialog = Page.GetByRole(AriaRole.Dialog, new() { Name = "Änderungen verwerfen?" });

        // Act & Assert: go back, but stay
        await Page.EvaluateAsync("history.back()");
        await dialog.GetByRole(AriaRole.Button, new() { Name = "Weiter bearbeiten" }).ClickAsync();
        await Expect(dialog).ToBeHiddenAsync();
        await Expect(Keywords).ToHaveValueAsync("Wetter");

        // Act & Assert: the browser asks before reloading the page
        TaskCompletionSource<string> question = new(TaskCreationOptions.RunContinuationsAsynchronously);
        Page.Dialog += async (_, browserDialog) =>
        {
            question.TrySetResult(browserDialog.Type);
            await browserDialog.DismissAsync();
        };
        await Page.EvaluateAsync("setTimeout(() => location.reload())");
        Assert.Equal("beforeunload", await question.Task.WaitAsync(TimeSpan.FromSeconds(30)));
        await Expect(Keywords).ToHaveValueAsync("Wetter");

        // Act & Assert: discard the changes
        await Page.GetByRole(AriaRole.Link, new() { Name = "Zurück zur Übersicht" }).ClickAsync();
        await dialog.GetByRole(AriaRole.Button, new() { Name = "Verwerfen" }).ClickAsync();
        await Expect(title).ToBeVisibleAsync();
    }

    /// <summary>
    /// Tests that signing out never asks about unsaved changes (F17). Otherwise, the user could stay on the page, and the
    /// next one could see their data.
    /// </summary>
    [Fact]
    public async Task Signing_out_discards_unsaved_changes()
    {
        // Arrange
        await RegisterAsync();
        await Page.GotoAsync("/news-settings/new");
        await Keywords.FillAsync("Klima");
        Page.Dialog += async (_, browserDialog) => await browserDialog.DismissAsync();

        // Act & Assert
        await SignOutAsync(Page);
    }

    /// <summary>
    /// Tests that the home page shows a poster for each newsletter. It opens the settings, and both going back and saving
    /// lead to the home page again.
    /// </summary>
    [Theory]
    [InlineData(1280, 720)]
    [InlineData(390, 844)]
    public async Task Poster_on_home_page_opens_the_newsletter(int width, int height)
    {
        // Arrange
        await Page.SetViewportSizeAsync(width, height);
        await CreateNewsletterAsync();
        await Page.GotoAsync("/home");
        ILocator poster = Page.GetByRole(AriaRole.Link, new() { Name = "Klima, Energie bearbeiten", Exact = true });

        // Act & Assert: back
        await poster.ClickAsync();
        await Expect(Page).ToHaveURLAsync(new Regex("/news-settings/[0-9]+[?]from=home$"));
        await Page.GetByRole(AriaRole.Link, new() { Name = "← Zurück zur Startseite" }).ClickAsync();
        await Expect(Page).ToHaveURLAsync("/home");

        // Act & Assert: save. A click anywhere on the poster opens it, here next to the large time.
        await Page.Locator("article.newsletter-poster").ClickAsync(new() { Position = new() { X = 30, Y = 100 } });
        await Keywords.FillAsync("Klima, Energie, Wasser");
        await Button("News-Konfiguration speichern").ClickAsync();
        await Expect(Page).ToHaveURLAsync("/home");
        await Expect(Page.GetByRole(AriaRole.Link, new() { Name = "Klima, Energie, Wasser bearbeiten", Exact = true })).ToBeVisibleAsync();
    }

    /// <summary>
    /// Tests that the page of a newsletter shows its deliveries and, on request, what it would send now. On phones, nothing
    /// is wider than the screen.
    /// </summary>
    [Theory]
    [InlineData(1280, 720)]
    [InlineData(390, 844)]
    public async Task Newsletter_shows_its_deliveries_and_a_preview(int width, int height)
    {
        // Arrange
        await Page.SetViewportSizeAsync(width, height);
        string email = await RegisterAsync();
        await _fixture.VerifyEmailAsync(email);
        await Page.GotoAsync("/news-settings/new");
        await Keywords.FillAsync("Klima, Energie");
        await Button("Mo").ClickAsync();
        await Button("News-Konfiguration speichern").ClickAsync();
        await Expect(Page).ToHaveURLAsync("/news-settings");
        await _fixture.AddDeliveryAsync(email, new DateTime(2026, 11, 30, 7, 0, 0, DateTimeKind.Utc), sent: true);
        await _fixture.AddDeliveryAsync(email, new DateTime(2026, 12, 7, 7, 0, 0, DateTimeKind.Utc), sent: false);
        await FakeNewsletterPreviewAsync();

        // Act
        await EditLink.ClickAsync();

        // Assert: the deliveries, newest first, in the time zone of the browser (Berlin)
        ILocator deliveries = Page.Locator(".nl-history__item");
        await Expect(deliveries).ToHaveCountAsync(2);
        await Expect(deliveries.First).ToContainTextAsync("Mo, 07.12.2026, 08:00");
        await Expect(deliveries.First).ToContainTextAsync("Fehlgeschlagen");
        await Expect(deliveries.Nth(1)).ToContainTextAsync("Mo, 30.11.2026, 08:00");
        await Expect(deliveries.Nth(1)).ToContainTextAsync("Um 08:00 verschickt.");

        // Act & Assert: the preview
        await Button("Vorschau laden").ClickAsync();
        await Expect(Page.Locator(".nl-preview__item")).ToHaveCountAsync(2);
        await Expect(Page.GetByRole(AriaRole.Link, new() { Name = "Neue Züge" })).ToHaveAttributeAsync("href", "https://news.test/1");
        Assert.Equal(width, await Page.EvaluateAsync<int>("document.documentElement.scrollWidth"));
    }

    private ILocator Keywords => Page.GetByLabel("Schlagworte");

    private ILocator EditLink => Page.GetByRole(AriaRole.Link, new() { Name = "„Klima, Energie“ bearbeiten" });

    /// <returns>The title in the list.</returns>
    private async Task<ILocator> CreateNewsletterAsync()
    {
        await _fixture.VerifyEmailAsync(await RegisterAsync());
        await Page.GotoAsync("/news-settings");
        await Page.GetByRole(AriaRole.Link, new() { Name = "Neue News-Einstellung" }).ClickAsync();
        await Page.GetByLabel("Schlagworte").FillAsync("Klima, Energie");
        await Button("Mo").ClickAsync();
        await Button("News-Konfiguration speichern").ClickAsync();
        ILocator title = Page.GetByRole(AriaRole.Heading, new() { Name = "Klima, Energie" });
        await Expect(title).ToBeVisibleAsync();
        return title;
    }
}

using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace Hermes.BrowserTests;

/// <summary>
/// Tests using Hermes with the keyboard in a real browser.
/// </summary>
public sealed class KeyboardTests(BrowserFixture fixture) : BrowserTest(fixture)
{
    /// <summary>
    /// Returns what is wrong with the focused element, or an empty text. Returns null if no element has the focus, e.g. after
    /// the last one. The outline can also be around the whole field, or around the visible part of a switch.
    /// </summary>
    private const string FIND_FOCUS_PROBLEMS =
        """
        async () => {
          const element = document.activeElement;
          if (element === document.body) {
            return null;
          }

          // Some animations never end. The poster has its brightest color in the middle, so it needs the darkest outline.
          for (const animation of document.getAnimations()) {
            const { duration, endTime } = animation.effect.getComputedTiming();
            if (endTime === Infinity) {
              animation.pause();
              animation.currentTime = duration / 2;
            } else {
              animation.finish();
            }
          }


          const getColor = (color) => color.match(/[\d.]+/g).map(Number);
          const getBackground = (e) => {
            const color = getColor(getComputedStyle(e).backgroundColor);
            return color[3] === 0 ? (e.parentElement ? getBackground(e.parentElement) : [255, 255, 255]) : color;
          };
          const getLuminance = (color) => {
            const [r, g, b] = color.slice(0, 3).map((value) =>
              value / 255 <= 0.04045 ? value / 255 / 12.92 : ((value / 255 + 0.055) / 1.055) ** 2.4);
            return 0.2126 * r + 0.7152 * g + 0.0722 * b;
          };
          const hasOutline = (e) => {
            const style = e && getComputedStyle(e);
            return style && style.opacity !== '0' && (style.outlineStyle === 'auto' || (style.outlineStyle !== 'none' && parseFloat(style.outlineWidth) >= 2));
          };

          const problems = [];
          const outlined = [element, element.parentElement, element.nextElementSibling].find(hasOutline);
          if (outlined) {
            const style = getComputedStyle(outlined);
            const isInside = parseFloat(style.outlineOffset) < 0;
            const colors = [getColor(style.outlineColor), getBackground(isInside ? outlined : outlined.parentElement)];
            const [darker, lighter] = colors.map(getLuminance).sort((a, b) => a - b);
            if (style.outlineStyle !== 'auto' && (lighter + 0.05) / (darker + 0.05) < 3) {
              problems.push('contrast of the outline');
            }
          } else {
            problems.push('no outline');
          }

          // Browsers need some frames to scroll to the element.
          const isVisible = () => {
            const { left, top, width, height } = (outlined ?? element).getBoundingClientRect();
            return [[0.5, 0.5], [0.1, 0.5], [0.9, 0.5], [0.5, 0.1], [0.5, 0.9]].some(([x, y]) => {
              const hit = document.elementFromPoint(left + x * width, top + y * height);
              return hit && (hit.contains(element) || element.contains(hit));
            });
          };
          for (let frames = 0; frames < 60 && !isVisible(); frames++) {
            await new Promise(requestAnimationFrame);
          }
          if (!isVisible()) {
            problems.push('hidden');
          }

          const name = element.getAttribute('aria-label') ?? (element.textContent.trim() || element.id || element.tagName);
          return problems.length > 0 ? `${name.slice(0, 40)} (${problems.join(', ')})` : '';
        }
        """;

    private readonly BrowserFixture _fixture = fixture;
    private readonly List<string> _problems = [];

    /// <summary>
    /// Tests that Enter sends all forms (A11Y-2). Except for the search in the feed, it used to do nothing.
    /// </summary>
    [Fact]
    public async Task Enter_sends_forms()
    {
        // Act & Assert: register
        string email = $"{Guid.NewGuid():N}@example.test";
        await Page.GotoAsync("/register");
        await Page.GetByLabel("Name").FillAsync("Erika");
        await Page.GetByLabel("E-Mail").FillAsync(email);
        await FillAndSendAsync("Passwort", PASSWORD);
        await Expect(Page).ToHaveURLAsync("/home");

        // Act & Assert: profile
        await Page.GotoAsync("/user-settings");
        await FillAndSendAsync("Name", "Max");
        await Expect(Page.GetByText("Profil erfolgreich gespeichert.")).ToBeVisibleAsync();

        // Act & Assert: feed
        await Page.GotoAsync("/feed");
        await FillAndSendAsync("Suchbegriffe", "Klima");
        await Expect(Page.GetByText("Bereit für deine Suche")).ToBeHiddenAsync();

        // Act & Assert: newsletter form
        await _fixture.VerifyEmailAsync(email);
        await Page.GotoAsync("/news-settings/new");
        await Button("Mo").ClickAsync();
        await FillAndSendAsync("Schlagworte", "Klima");
        await Expect(Page.GetByRole(AriaRole.Heading, new() { Name = "Klima" })).ToBeVisibleAsync();

        // Act & Assert: filters of the list
        await Button("Filter anzeigen").ClickAsync();
        await FillAndSendAsync("Suche (Schlagworte)", "Wetter");
        await Expect(Page.GetByText("Keine Einträge für die aktuellen Filter.")).ToBeVisibleAsync();

        // Act & Assert: sign in. Only Hermes checks the address, so its message appears instead of one from the browser.
        await SignOutAsync(Page);
        await Page.GetByLabel("E-Mail-Adresse").FillAsync("wrong");
        await FillAndSendAsync("Passwort", PASSWORD);
        await Expect(Page.GetByRole(AriaRole.Alert)).ToContainTextAsync("E-Mail");
        await Page.GetByLabel("E-Mail-Adresse").FillAsync(email);
        await FillAndSendAsync("Passwort", PASSWORD);
        await Expect(Page).ToHaveURLAsync("/home");
    }

    /// <summary>
    /// Tests that Enter in a dropdown does not send the form around it, e.g. while searching for a language.
    /// </summary>
    [Fact]
    public async Task Enter_in_a_dropdown_does_not_send_the_form()
    {
        // Arrange
        await RegisterAsync();
        await Page.GotoAsync("/news-settings/new");
        ILocator dropdown = Page.Locator("details", new() { HasText = "Noch keine Sprache gewählt" });
        await dropdown.Locator("summary").PressAsync("Enter");

        // Act
        await FillAndSendAsync("Sprachen durchsuchen…", "Deutsch");
        ILocator german = Page.GetByLabel("Deutsch", new() { Exact = true });
        await german.PressAsync("Enter");

        // Assert: the form would show an error, because no day is selected. The app handles the keys one after the other.
        await german.PressAsync("Space");
        await Expect(Page.Locator("summary", new() { HasText = "Deutsch" })).ToBeVisibleAsync();
        Assert.Equal(0, await Page.GetByRole(AriaRole.Alert).CountAsync());
    }

    /// <summary>
    /// Tests that users always see which element has the focus (A11Y-8): it has an outline with enough contrast, and neither
    /// the navigation nor messages hide it completely. These are the rules 2.4.7, 1.4.11, and 2.4.11 of WCAG 2.2. The window
    /// is not high, so the pages have to scroll.
    /// </summary>
    [Theory]
    [InlineData(ColorScheme.Light)]
    [InlineData(ColorScheme.Dark)]
    public async Task Focus_is_always_visible(ColorScheme design)
    {
        await Page.EmulateMediaAsync(new PageEmulateMediaOptions { ColorScheme = design });
        await Page.SetViewportSizeAsync(1280, 600);

        // Act: visitors
        await Page.GotoAsync("/login");
        await Expect(Button("Anmelden")).ToBeVisibleAsync();
        await CheckFocusAsync("login");
        await Page.GotoAsync("/register");
        await Expect(Button("Registrieren")).ToBeVisibleAsync();
        await CheckFocusAsync("registration");

        // Act: users, first with a message
        await _fixture.VerifyEmailAsync(await RegisterAsync());
        await Expect(Page.Locator(".toast-item")).ToBeVisibleAsync();
        await CheckFocusAsync("home");
        await Page.GotoAsync("/user-settings");
        await Expect(Button("Profil aktualisieren")).ToBeVisibleAsync();
        await CheckFocusAsync("profile");
        await Button("Benutzer löschen").ClickAsync();
        await Expect(Page.GetByRole(AriaRole.Dialog)).ToBeVisibleAsync();
        await CheckFocusAsync("dialog");

        await Page.GotoAsync("/news-settings/new");
        await Page.GetByLabel("Schlagworte").FillAsync("Klima");
        await Button("Mo").ClickAsync();
        await Button("+ weitere Zeit").ClickAsync();
        await Page.GetByText("Noch keine Kategorie gewählt").ClickAsync();
        await CheckFocusAsync("newsletter form");
        await Button("News-Konfiguration speichern").ClickAsync();
        await Expect(Page.GetByRole(AriaRole.Heading, new() { Name = "Klima" })).ToBeVisibleAsync();
        await Button("Filter anzeigen").ClickAsync();
        await CheckFocusAsync("newsletters");

        await SearchInFeedAsync();
        await CheckFocusAsync("feed");

        // Act: an error stays, and on a phone, it uses the whole width
        await Page.SetViewportSizeAsync(360, 740);
        await Page.GotoAsync("/user-settings");
        await Expect(Button("Profil aktualisieren")).ToBeVisibleAsync();
        await Page.RouteAsync("**/session", route => route.Request.Method == "DELETE" ? route.AbortAsync() : route.ContinueAsync());
        await OpenMenuIfFoldedAsync(Page);
        await Button("Abmelden").ClickAsync();
        await Expect(Page.GetByText("Das Abmelden hat nicht geklappt.")).ToBeVisibleAsync();
        await CheckFocusAsync("profile with an error on a phone");

        // Assert
        Assert.True(_problems.Count == 0, string.Join(Environment.NewLine, _problems));
    }

    /// <summary>
    /// Tests that the outline has enough contrast even if the mouse is over the focused button (A11Y-12). The outline of this
    /// button is inside, so it needs another color when the background changes.
    /// </summary>
    [Theory]
    [InlineData(ColorScheme.Light)]
    [InlineData(ColorScheme.Dark)]
    public async Task Focus_is_visible_if_the_mouse_is_over_the_button(ColorScheme design)
    {
        await Page.EmulateMediaAsync(new PageEmulateMediaOptions { ColorScheme = design });
        await Page.GotoAsync("/login");
        ILocator button = Button("Passwort anzeigen");
        await button.HoverAsync();

        await Page.GetByLabel("Passwort", new() { Exact = true }).FocusAsync();
        await Page.Keyboard.PressAsync("Tab");

        await Expect(button).ToBeFocusedAsync();
        Assert.Equal("", await Page.EvaluateAsync<string?>(FIND_FOCUS_PROBLEMS));
    }

    /// <summary>
    /// Tests that nothing moves if users have turned this off in their system (A11Y-8), e.g. because it makes them dizzy.
    /// </summary>
    [Fact]
    public async Task Nothing_moves_if_users_have_turned_this_off()
    {
        await Page.EmulateMediaAsync(new PageEmulateMediaOptions { ReducedMotion = ReducedMotion.Reduce });

        // Act & Assert: the poster
        await Page.GotoAsync("/login");
        await Expect(Button("Anmelden")).ToBeVisibleAsync();
        await AssertNothingMovesAsync();

        // Act & Assert: the home page with a message
        await RegisterAsync();
        await Expect(Page.Locator(".toast-item")).ToBeVisibleAsync();
        await AssertNothingMovesAsync();

        // Act & Assert: the list is loading, because the API never answers
        await Page.RouteAsync("**/api/**", _ => Task.CompletedTask);
        await Page.GetByLabel("Hauptmenü").GetByRole(AriaRole.Link, new() { Name = "News" }).ClickAsync();
        await Expect(Page.Locator(".hermes-skeleton").First).ToBeVisibleAsync();
        await AssertNothingMovesAsync();

        async Task AssertNothingMovesAsync() => Assert.Equal("", await Page.EvaluateAsync<string>(
            "document.getAnimations().filter(a => a.effect.getComputedTiming().activeDuration > 1).map(a => a.animationName ?? a.transitionProperty).join()"));
    }

    /// <summary>
    /// Moves the focus through the whole page and back, because the navigation can only hide elements on the way back.
    /// Collects the problems, so one test run shows them all.
    /// </summary>
    private async Task CheckFocusAsync(string page)
    {
        foreach (string key in new[] { "Tab", "Shift+Tab" })
        {
            int count = 0;
            while (count < 100)
            {
                await Page.Keyboard.PressAsync(key);
                if (await Page.EvaluateAsync<string?>(FIND_FOCUS_PROBLEMS) is not { } problem)
                    break;

                count++;
                if (problem.Length > 0)
                    _problems.Add($"{page}, {key}: {problem}");
            }

            Assert.InRange(count, 3, 99);
        }
    }

    private async Task FillAndSendAsync(string label, string text)
    {
        ILocator input = Page.GetByLabel(label, new() { Exact = true });
        await input.FillAsync(text);
        await input.PressAsync("Enter");
    }
}

using Deque.AxeCore.Commons;
using Deque.AxeCore.Playwright;
using Hermes.Application.DTOs.Email;
using Hermes.Notifications.Adapters.Outbound.Rendering.Services;
using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace Hermes.BrowserTests;

/// <summary>
/// Checks the real mails with axe (A11Y-11), because they are HTML pages, too.
/// </summary>
public sealed class MailTests(BrowserFixture fixture) : BrowserTest(fixture)
{
    private const string SETTINGS_URL = "https://hermes.test/settings";

    /// <summary>The rules for WCAG 2.2 (levels A and AA) that can be checked automatically.</summary>
    private static readonly AxeRunOptions _rules = new()
    {
        RunOnly = new RunOnlyOptions { Type = "tag", Values = ["wcag2a", "wcag2aa", "wcag21a", "wcag21aa", "wcag22aa"] }
    };

    private static readonly DateTime _time = new(2026, 11, 30, 8, 0, 0);

    /// <summary>
    /// Tests a newsletter with an article that has everything, and one without an image or a link. The image contains the
    /// data of one pixel.
    /// </summary>
    [Fact]
    public async Task Newsletter_is_accessible()
    {
        string html = await new NewsletterHtmlService().RenderNewsletterAsync(new NewsletterRenderRequestDto(
            "Erika",
            _time,
            [
                new NewsletterArticleItemDto("Technik", "Neue Züge", "Sie sind schneller.", "https://news.test/1", "data:image/gif;base64,R0lGODlhAQABAAAAACw="),
                new NewsletterArticleItemDto("Demo", "Erfundene Nachricht", "Sie hat weder Bild noch Link.", "", "")
            ],
            "https://hermes.test/unsubscribe",
            SETTINGS_URL));

        await AssertIsAccessibleAsync(html);
    }

    /// <summary>
    /// Tests the verification mail. The link in its text is underlined, so users can easily see it.
    /// </summary>
    [Fact]
    public async Task Verification_mail_is_accessible()
    {
        string html = await new VerificationHtmlService().RenderVerificationAsync(new VerificationRenderRequest(
            "Erika", _time, "erika@example.test", "481516", "support@example.test", SETTINGS_URL));

        await AssertIsAccessibleAsync(html);
        await Expect(Page.GetByRole(AriaRole.Link, new() { Name = "support@example.test" }))
            .ToHaveCSSAsync("text-decoration-line", "underline");
    }

    /// <summary>
    /// Also tests that the tables are only for the layout. Otherwise, screen readers would read their rows and columns.
    /// </summary>
    private async Task AssertIsAccessibleAsync(string html)
    {
        await Page.SetContentAsync(html);
        AxeResult result = await Page.RunAxe(_rules);
        List<string> problems =
        [
            .. from violation in result.Violations
               from node in violation.Nodes
               select $"{violation.Id} {node.Html} {string.Join(' ', node.Any.Concat(node.All).Concat(node.None).Select(check => check.Message))}"
        ];

        Assert.True(problems.Count == 0, string.Join(Environment.NewLine, problems));
        Assert.NotEqual(0, await Page.Locator("table").CountAsync());
        Assert.Equal(0, await Page.Locator("table:not([role=presentation])").CountAsync());
    }
}

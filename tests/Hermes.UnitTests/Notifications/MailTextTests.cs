using System.Net;
using System.Text.RegularExpressions;
using Hermes.Application.DTOs.Email;
using Hermes.Notifications.Adapters.Outbound.Rendering.Services;
using Xunit;

namespace Hermes.UnitTests.Notifications;

/// <summary>
/// Tests that the plain text of the mails contains everything that their HTML version shows, including all links. So a
/// change in only one of the two is noticed.
/// </summary>
public sealed class MailTextTests
{
    private static readonly DateTime _time = new(2026, 11, 30, 8, 0, 0);

    [Fact]
    public void Newsletter_Should_HaveSameContentAsText() =>
        AssertSameContent(new NewsletterRenderer().Render(new NewsletterRenderRequestDto(
            "Erika & Max",
            _time,
            [
                new NewsletterArticleItemDto("heise online", "Züge & <Busse>", "Sie sind \"schneller\".", "https://news.test/1?a=1&b=2", "https://img.test/1"),
                new NewsletterArticleItemDto("Demo", "Erfundene Nachricht", "Sie hat weder Bild noch Link.", "", "")
            ],
            "https://api.hermes.test/unsubscribe?token=abc&x=1",
            "https://hermes.test/news-settings")));

    [Fact]
    public void VerificationMail_Should_HaveSameContentAsText() =>
        AssertSameContent(new VerificationRenderer().Render(new VerificationRenderRequest(
            _time, "max&erika@example.test", "481516", "support@example.test", "https://hermes.test/user-settings")));

    [Fact]
    public void PasswordResetMail_Should_HaveSameContentAsText() =>
        AssertSameContent(new PasswordResetRenderer().Render(new PasswordResetRenderRequest(
            _time, "max&erika@example.test", "https://hermes.test/reset-password#user=1&token=abc", 60, "support@example.test")));

    private static void AssertSameContent(EmailBodyDto mail)
    {
        string body = Regex.Replace(mail.Html[mail.Html.IndexOf("<body", StringComparison.Ordinal)..], "<!--.*?-->", "", RegexOptions.Singleline);

        // The arrow after "Weiterlesen" and the dot between the links are only decoration.
        string[] texts =
        [
            .. Regex.Split(body, "<[^>]+>")
                .Select(text => Regex.Replace(WebUtility.HtmlDecode(text), @"\s+", " ").Trim(' ', '→'))
                .Where(text => text.Any(char.IsLetterOrDigit))
        ];
        string[] links =
        [
            .. Regex.Matches(body, "href=\"([^\"]+)\"")
                .Select(match => WebUtility.HtmlDecode(match.Groups[1].Value).Replace("mailto:", "", StringComparison.Ordinal))
        ];

        Assert.True(texts.Length >= 10, $"Only {texts.Length} texts found.");
        Assert.NotEmpty(links);
        Assert.DoesNotContain(texts.Concat(links), text => !mail.Text.Contains(text, StringComparison.Ordinal));
    }
}

using System.Globalization;
using Hermes.Application.DTOs.Email;
using Hermes.Notifications.Adapters.Outbound.Rendering.Builders;
using Hermes.Notifications.Adapters.Outbound.Rendering.DTOs;
using Hermes.Application.Ports.Outbound.Notifications;

namespace Hermes.Notifications.Adapters.Outbound.Rendering.Services;

/// <summary>
/// Creates newsletters as HTML and plain text from the same contents.
/// </summary>
public sealed class NewsletterRenderer : INewsletterRenderer
{
    private const int MAX_ARTICLES = 10;
    private static readonly CultureInfo _culture = CultureInfo.GetCultureInfo("de-DE");

    /// <inheritdoc />
    public EmailBodyDto Render(NewsletterRenderRequestDto request)
    {
        ArgumentNullException.ThrowIfNull(request);

        string dateDisplay = request.LocalTime.ToString("dddd, dd. MMMM yyyy", _culture);

        string greeting = request.LocalTime.Hour switch
        {
            < 12 => "Guten Morgen",
            < 18 => "Guten Tag",
            _ => "Guten Abend"
        };

        string intro = string.IsNullOrWhiteSpace(request.UserDisplayName)
            ? $"{greeting}! Hier sind die wichtigsten Nachrichten."
            : $"{greeting}, {request.UserDisplayName}! Hier sind die wichtigsten Nachrichten.";

        NewsletterHeaderContentDto header = new(
            Header: "HERMES",
            Header2: "Dein täglicher News-Überblick",
            DateDisplay: dateDisplay,
            Intro: intro);

        List<NewsletterItemContentDto> items = request.Articles
            .Take(MAX_ARTICLES)
            .Select(a => new NewsletterItemContentDto(
                Category: a.Category,
                Title: a.Title,
                Content: a.Content,
                Url: a.Url,
                ImageUrl: a.ImageUrl))
            .ToList();

        NewsletterFooterContentDto footer = new(
            InfoFooter: "Du erhältst diese E-Mail, weil du den Hermes Newsletter abonniert hast.",
            DeaboUrl: request.UnsubscribeUrl,
            SettingsUrl: request.SettingsUrl);

        return new EmailBodyDto(
            Html: NewsletterHtmlHelper.Build(header, items, footer),
            Text: NewsletterTextHelper.Build(header, items, footer));
    }
}

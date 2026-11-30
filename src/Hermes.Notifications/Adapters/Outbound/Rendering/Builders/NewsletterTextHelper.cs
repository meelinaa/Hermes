using Hermes.Notifications.Adapters.Outbound.Rendering.DTOs;

namespace Hermes.Notifications.Adapters.Outbound.Rendering.Builders;

/// <summary>
/// Creates the plain text of newsletters. Except for the images, it contains everything that the HTML version shows.
/// </summary>
internal static class NewsletterTextHelper
{
    public static string Build(
        NewsletterHeaderContentDto header,
        IEnumerable<NewsletterItemContentDto> items,
        NewsletterFooterContentDto footer) =>
        PlainText.Join(
        [
            [header.Header, header.Header2, header.DateDisplay],
            [header.Intro],
            .. items.SelectMany(BuildItem),
            [PlainText.SEPARATOR],
            [footer.InfoFooter, $"Abmelden: {footer.DeaboUrl}", $"Einstellungen ändern: {footer.SettingsUrl}"],
            ["© Hermes · Alle Rechte vorbehalten"],
        ]);

    private static string?[][] BuildItem(NewsletterItemContentDto item) =>
    [
        [PlainText.SEPARATOR],
        [
            $"{item.Title} ({item.Category})",
            item.Content,
            string.IsNullOrWhiteSpace(item.Url) ? null : $"Weiterlesen: {item.Url}",
        ],
    ];
}

using System.Text;
using Hermes.Notifications.Adapters.Outbound.Rendering.DTOs;

namespace Hermes.Notifications.Adapters.Outbound.Rendering.Builders;

/// <summary>
/// Creates the HTML of newsletters from a header, the articles, and a footer.
/// </summary>
internal static class NewsletterHtmlHelper
{
    private static readonly string _header = HtmlTemplate.Read("NewsletterHeader.html");
    private static readonly string _item = HtmlTemplate.Read("NewsletterItem.html");
    private static readonly string _image = HtmlTemplate.Read("NewsletterItemImage.html");
    private static readonly string _link = HtmlTemplate.Read("NewsletterItemLink.html");
    private static readonly string _footer = HtmlTemplate.Read("NewsletterFooter.html");

    /// <summary>
    /// Assembles full HTML content by substituting DTO values into embedded HTML templates.
    /// </summary>
    /// <param name="header">The header content DTO.</param>
    /// <param name="items">The collection of article item content DTOs.</param>
    /// <param name="footer">The footer content DTO.</param>
    /// <returns>The complete rendered newsletter HTML string.</returns>
    public static string Build(
        NewsletterHeaderContentDto header,
        IEnumerable<NewsletterItemContentDto> items,
        NewsletterFooterContentDto footer)
    {
        string headerHtml = HtmlTemplate.Fill(_header, new Dictionary<string, string?>
        {
            ["HEADER"] = header.Header,
            ["HEADER2"] = header.Header2,
            ["DATE"] = header.DateDisplay,
            ["INTRO"] = header.Intro,
        });

        StringBuilder itemsBuilder = new();
        foreach (NewsletterItemContentDto item in items)
        {
            // Articles without an image or a link, such as those in demo mode, do not get an empty one. Both templates are
            // inserted first, because they contain placeholders themselves.
            string template = _item
                .Replace("{{IMAGE}}", string.IsNullOrWhiteSpace(item.ImageUrl) ? string.Empty : _image, StringComparison.Ordinal)
                .Replace("{{LINK}}", string.IsNullOrWhiteSpace(item.Url) ? string.Empty : _link, StringComparison.Ordinal);

            itemsBuilder.Append(HtmlTemplate.Fill(template, new Dictionary<string, string?>
            {
                ["CATEGORY"] = item.Category,
                ["TITLE"] = item.Title,
                ["CONTENT"] = item.Content,
                ["URL"] = item.Url,
                ["IMAGEURL"] = item.ImageUrl,
            }));
        }

        string footerHtml = HtmlTemplate.Fill(_footer, new Dictionary<string, string?>
        {
            ["INFOFOOTER"] = footer.InfoFooter,
            ["DEABOURLFOOTER"] = footer.DeaboUrl,
            ["SETTINGSFOOTER"] = footer.SettingsUrl,
        });

        return string.Concat(headerHtml, itemsBuilder.ToString(), footerHtml);
    }
}

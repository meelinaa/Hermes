using System.Reflection;
using System.Text;
using Hermes.Notifications.Adapters.Outbound.Rendering.DTOs;
using Hermes.Notifications.Adapters.Outbound.Rendering.Providers;

namespace Hermes.Notifications.Adapters.Outbound.Rendering.Builders;

/// <summary>
/// Internal builder class for assembling newsletter HTML bodies from header, item, and footer components.
/// </summary>
public sealed class NewsletterHtmlHelper
{
    /// <summary>
    /// Assembles full HTML content by substituting DTO values into embedded HTML templates.
    /// </summary>
    /// <param name="header">The header content DTO.</param>
    /// <param name="items">The collection of article item content DTOs.</param>
    /// <param name="footer">The footer content DTO.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The complete rendered newsletter HTML string.</returns>
    public static async Task<string> BuildAsync(
        NewsletterHeaderContentDto header,
        IEnumerable<NewsletterItemContentDto> items,
        NewsletterFooterContentDto footer,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(header);
        ArgumentNullException.ThrowIfNull(items);
        ArgumentNullException.ThrowIfNull(footer);

        Assembly assembly = typeof(NewsletterHtmlHelper).Assembly;

        string headerTpl = await EmbeddedTemplateProvider.ReadEmbeddedTemplateAsync(assembly, "NewsletterHeader.html", cancellationToken).ConfigureAwait(false);
        string itemTpl = await EmbeddedTemplateProvider.ReadEmbeddedTemplateAsync(assembly, "NewsletterItem.html", cancellationToken).ConfigureAwait(false);
        string imageTpl = await EmbeddedTemplateProvider.ReadEmbeddedTemplateAsync(assembly, "NewsletterItemImage.html", cancellationToken).ConfigureAwait(false);
        string linkTpl = await EmbeddedTemplateProvider.ReadEmbeddedTemplateAsync(assembly, "NewsletterItemLink.html", cancellationToken).ConfigureAwait(false);
        string footerTpl = await EmbeddedTemplateProvider.ReadEmbeddedTemplateAsync(assembly, "NewsletterFooter.html", cancellationToken).ConfigureAwait(false);

        string headerHtml = HtmlTemplate.Fill(headerTpl, new Dictionary<string, string?>
        {
            ["HEADER"] = header.Header,
            ["HEADER2"] = header.Header2,
            ["DATE"] = header.DateDisplay,
            ["INTRO"] = header.Intro,
        });

        StringBuilder itemsBuilder = new();
        foreach (NewsletterItemContentDto item in items)
        {
            cancellationToken.ThrowIfCancellationRequested();

            // Articles without an image or a link, such as those in demo mode, do not get an empty one. Both templates are
            // inserted first, because they contain placeholders themselves.
            string template = itemTpl
                .Replace("{{IMAGE}}", string.IsNullOrWhiteSpace(item.ImageUrl) ? string.Empty : imageTpl, StringComparison.Ordinal)
                .Replace("{{LINK}}", string.IsNullOrWhiteSpace(item.Url) ? string.Empty : linkTpl, StringComparison.Ordinal);

            itemsBuilder.Append(HtmlTemplate.Fill(template, new Dictionary<string, string?>
            {
                ["CATEGORY"] = item.Category,
                ["TITLE"] = item.Title,
                ["CONTENT"] = item.Content,
                ["URL"] = item.Url,
                ["IMAGEURL"] = item.ImageUrl,
            }));
        }

        string footerHtml = HtmlTemplate.Fill(footerTpl, new Dictionary<string, string?>
        {
            ["INFOFOOTER"] = footer.InfoFooter,
            ["DEABOURLFOOTER"] = footer.DeaboUrl,
            ["SETTINGSFOOTER"] = footer.SettingsUrl,
        });

        return string.Concat(headerHtml, itemsBuilder.ToString(), footerHtml);
    }
}

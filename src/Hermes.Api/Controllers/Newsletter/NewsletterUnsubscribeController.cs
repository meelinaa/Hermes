using System.Security.Cryptography;
using FluentResults;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;

using Hermes.Api.Pages;
using Hermes.Application.Constants;
using Hermes.Application.Options.External;
using Hermes.Application.Ports.Inbound;
using Hermes.Domain.ValueObjects;

namespace Hermes.Api.Controllers.Newsletter;

/// <summary>
/// Serves the signed unsubscribe link of newsletter mails. Both methods use the same URL:
/// <list type="bullet">
/// <item><c>GET</c> (link in the mail) only shows a confirmation page. Mail scanners open links automatically, so it changes nothing.</item>
/// <item><c>POST</c> unsubscribes. It is sent by the button on that page and by the mail client's own unsubscribe button (RFC 8058).</item>
/// </list>
/// The pages are plain HTML without scripts, so they work in every browser and do not depend on the web frontend.
/// </summary>
/// <remarks>
/// <para>No login and no anti-forgery token: the signed token in the URL is the only authorization, and no cookies are used.</para>
/// <para>
/// No rate limit on purpose: mail providers send one-click requests for many recipients from a few IP addresses, and a
/// rejected request would mean a failed unsubscribe. Invalid tokens are rejected before any database access.
/// </para>
/// </remarks>
[AllowAnonymous]
[ApiController]
[ApiExplorerSettings(IgnoreApi = true)]
[Route(NewsletterLinkConstants.UNSUBSCRIBE_PATH)]
public class NewsletterUnsubscribeController(
    INewsletterUnsubscribeService unsubscribeService,
    IOptions<HermesSiteUrlsOptions> siteUrls) : ControllerBase
{
    private const string HTML_CONTENT_TYPE = "text/html; charset=utf-8";
    private const int STYLE_NONCE_BYTES = 16;

    /// <summary>
    /// Shows the confirmation page for a valid link. Changes nothing.
    /// </summary>
    /// <param name="token">The signed token from the link.</param>
    /// <returns>200 with the confirmation page, or 400 with an error page if the link is invalid.</returns>
    [HttpGet]
    public ContentResult ShowConfirmation([FromQuery(Name = NewsletterLinkConstants.UNSUBSCRIBE_TOKEN_PARAMETER)] string? token)
    {
        string styleNonce = SetPageHeaders();
        Result<NewsletterId> checkResult = unsubscribeService.CheckToken(token);

        return checkResult.IsFailed
            ? InvalidLinkPage(styleNonce)
            : HtmlPage(NewsletterUnsubscribePage.RenderConfirmation(checkResult.Value.Value, styleNonce), StatusCodes.Status200OK);
    }

    /// <summary>
    /// Unsubscribes the recipient from the newsletter the link belongs to. Can be repeated safely.
    /// The request body is ignored, so both the confirmation page and one-click requests (<c>List-Unsubscribe=One-Click</c>) work.
    /// </summary>
    /// <param name="token">The signed token from the link.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>200 with a success page, or 400 with an error page if the link is invalid.</returns>
    [HttpPost]
    public async Task<ContentResult> Unsubscribe(
        [FromQuery(Name = NewsletterLinkConstants.UNSUBSCRIBE_TOKEN_PARAMETER)] string? token,
        CancellationToken cancellationToken)
    {
        string styleNonce = SetPageHeaders();
        Result<NewsletterId> unsubscribeResult = await unsubscribeService.UnsubscribeAsync(token, cancellationToken).ConfigureAwait(false);

        return unsubscribeResult.IsFailed
            ? InvalidLinkPage(styleNonce)
            : HtmlPage(
                NewsletterUnsubscribePage.RenderSuccess(unsubscribeResult.Value.Value, SettingsUrl, styleNonce),
                StatusCodes.Status200OK);
    }

    private string SettingsUrl => $"{siteUrls.Value.PublicBaseUrl.TrimEnd('/')}/{NewsletterLinkConstants.SETTINGS_PATH}";

    private ContentResult InvalidLinkPage(string styleNonce) =>
        HtmlPage(
            NewsletterUnsubscribePage.RenderInvalidLink(SettingsUrl, siteUrls.Value.SupportEmail, styleNonce),
            StatusCodes.Status400BadRequest);

    private ContentResult HtmlPage(string html, int statusCode) =>
        new() { Content = html, ContentType = HTML_CONTENT_TYPE, StatusCode = statusCode };

    /// <summary>
    /// Replaces the API's default headers, which block inline styles, with stricter ones for this page: only its own style
    /// block and its own form are allowed. The URL contains the token, so it is neither cached nor sent to linked pages.
    /// </summary>
    /// <returns>The random value that allows the page's inline style block.</returns>
    private string SetPageHeaders()
    {
        string styleNonce = Convert.ToBase64String(RandomNumberGenerator.GetBytes(STYLE_NONCE_BYTES));

        Response.Headers.ContentSecurityPolicy =
            $"default-src 'none'; style-src 'nonce-{styleNonce}'; form-action 'self'; frame-ancestors 'none'; base-uri 'none';";
        Response.Headers["Referrer-Policy"] = "no-referrer";
        Response.Headers.CacheControl = "no-store";

        return styleNonce;
    }
}

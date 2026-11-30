using Hermes.Application.DTOs.Email;

namespace Hermes.Application.Ports.Outbound.Notifications;

/// <summary>
/// Creates the content of newsletters. The Notifications layer implements it, so the Application layer contains no HTML.
/// </summary>
public interface INewsletterRenderer
{
    /// <summary>
    /// Creates the content of a newsletter as HTML and plain text.
    /// </summary>
    /// <param name="request">The recipient, the articles, and the links.</param>
    EmailBodyDto Render(NewsletterRenderRequestDto request);
}

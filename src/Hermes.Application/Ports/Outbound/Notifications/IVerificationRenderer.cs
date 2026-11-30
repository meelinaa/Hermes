using Hermes.Application.DTOs.Email;

namespace Hermes.Application.Ports.Outbound.Notifications;

/// <summary>
/// Creates the content of verification mails. The Notifications layer implements it, so the Application layer contains no
/// HTML.
/// </summary>
public interface IVerificationRenderer
{
    /// <summary>
    /// Creates the content of a verification mail as HTML and plain text.
    /// </summary>
    /// <param name="request">The recipient, the code, and the links.</param>
    EmailBodyDto Render(VerificationRenderRequest request);
}

using Hermes.Application.DTOs.Email;

namespace Hermes.Application.Ports.Outbound.Notifications;

/// <summary>
/// Creates the content of mails with a link for a new password. The Notifications layer implements it.
/// </summary>
public interface IPasswordResetRenderer
{
    /// <summary>
    /// Creates the content of the mail as HTML and plain text.
    /// </summary>
    /// <param name="request">The recipient and the link.</param>
    EmailBodyDto Render(PasswordResetRenderRequest request);
}

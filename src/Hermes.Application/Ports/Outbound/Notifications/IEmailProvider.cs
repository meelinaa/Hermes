using Hermes.Application.DTOs.Email;

namespace Hermes.Application.Ports.Outbound.Notifications;

/// <summary>
/// Sends mails.
/// </summary>
public interface IEmailProvider
{
    /// <summary>
    /// Sends a mail and repeats this after temporary problems. Once the mail is being transferred, it can no longer be
    /// canceled, because it would be unclear whether it was sent.
    /// </summary>
    /// <param name="message">The mail.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <exception cref="EmailRejectedException">The mail server finally rejected the mail.</exception>
    Task SendAsync(EmailMessageDto message, CancellationToken cancellationToken = default);
}

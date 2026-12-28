namespace Hermes.Application.DTOs.Email;

/// <summary>
/// An email to be delivered by the outbound email adapter.
/// </summary>
/// <param name="To">The recipient.</param>
/// <param name="Subject">The subject line.</param>
/// <param name="Body">The content as HTML and plain text.</param>
/// <param name="Attachments">Optional attachments.</param>
/// <param name="OneClickUnsubscribeUrl">
/// Link that unsubscribes the recipient when a mail client sends a POST request to it (RFC 8058).
/// Set it for newsletters; leave it empty for transactional mails such as verification codes.
/// </param>
public sealed record EmailMessageDto(
    EmailRecipientDto To,
    string Subject,
    EmailBodyDto Body,
    IEnumerable<EmailAttachmentDto>? Attachments = null,
    string? OneClickUnsubscribeUrl = null);

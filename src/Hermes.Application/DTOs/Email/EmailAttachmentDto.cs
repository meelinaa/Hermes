namespace Hermes.Application.DTOs.Email;

/// <summary>
/// A file that is sent with a mail.
/// </summary>
public sealed record EmailAttachmentDto(string FileName, Stream Content, string ContentType);

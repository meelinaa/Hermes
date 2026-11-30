using Hermes.Application.DTOs.Email;
using Hermes.Application.Options.Email;
using Hermes.Application.Ports.Outbound.Notifications;
using MailKit.Net.Smtp;
using MailKit.Security;
using Microsoft.Extensions.Logging;
using MimeKit;
using MimeKit.Utils;
using Polly;
using Polly.Registry;

namespace Hermes.Notifications.Adapters.Outbound.Email;

/// <summary>
/// Sends mails over SMTP with MailKit.
/// </summary>
/// <param name="settings">The settings for the mail server and the sender.</param>
/// <param name="pipelineProvider">Provides the pipeline <see cref="PIPELINE_NAME"/>.</param>
/// <param name="logger">The logger.</param>
public sealed class SmtpEmailClient(
    EmailOptions settings,
    ResiliencePipelineProvider<string> pipelineProvider,
    ILogger<SmtpEmailClient> logger) : IEmailProvider
{
    /// <summary>
    /// The resilience pipeline that repeats failed attempts and limits how many mails are sent. The host has to register it.
    /// </summary>
    public const string PIPELINE_NAME = "smtp-retry";

    private readonly ResiliencePipeline _pipeline = pipelineProvider.GetPipeline(PIPELINE_NAME);

    /// <inheritdoc />
    public async Task SendAsync(EmailMessageDto message, CancellationToken cancellationToken = default)
    {
        // All attempts send the same mail with the same message ID, so mail programs can recognize duplicates.
        using MimeMessage mail = CreateMimeMessage(message);
        try
        {
            await _pipeline
                .ExecuteAsync(async token => await SendOnceAsync(mail, token).ConfigureAwait(false), cancellationToken)
                .ConfigureAwait(false);
        }
        catch (SmtpCommandException exception) when (SmtpErrors.IsFinal(exception))
        {
            throw new EmailRejectedException($"The mail server rejected the mail: {exception.Message}", exception);
        }
    }

    private async Task SendOnceAsync(MimeMessage mail, CancellationToken cancellationToken)
    {
        using SmtpClient smtp = new() { Timeout = settings.TimeoutSeconds * 1000 };
        await smtp.ConnectAsync(settings.Host, settings.Port, GetEncryption(settings), cancellationToken).ConfigureAwait(false);
        if (!string.IsNullOrWhiteSpace(settings.Username))
            await smtp.AuthenticateAsync(settings.Username, settings.Password ?? string.Empty, cancellationToken).ConfigureAwait(false);

        // From here on, only the time limit ends the attempt, not stopping the worker. Otherwise, nobody would know whether
        // the server has accepted the mail, and the next attempt could send it a second time.
        smtp.Timeout = (int)EmailOptions.MaxTransferTime.TotalMilliseconds;
        using CancellationTokenSource timeLimit = new(EmailOptions.MaxTransferTime);
        try
        {
            await smtp.SendAsync(mail, timeLimit.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException exception)
        {
            throw new TimeoutException("The mail server did not accept the mail in time.", exception);
        }

        try
        {
            // The mail has been sent but this has not been saved yet, so closing the connection must not take long.
            using CancellationTokenSource closingTimeLimit = new(TimeSpan.FromSeconds(5));
            await smtp.DisconnectAsync(quit: true, closingTimeLimit.Token).ConfigureAwait(false);
        }
        catch (Exception exception)
        {
            logger.LogWarning(exception, "The mail was sent, but the connection to the mail server could not be closed properly.");
        }
    }

    /// <summary>
    /// Returns how to encrypt the connection. Port 465 is encrypted from the start, and other ports switch to encryption
    /// (STARTTLS). If the server does not support this, sending fails instead of continuing without encryption.
    /// </summary>
    internal static SecureSocketOptions GetEncryption(EmailOptions settings) => settings switch
    {
        { EnableSsl: false } => SecureSocketOptions.None,
        { Port: 465 } => SecureSocketOptions.SslOnConnect,
        _ => SecureSocketOptions.StartTls,
    };

    /// <summary>
    /// Builds a MimeKit message with headers, reply-to, optional unsubscribe headers, and optional attachments.
    /// </summary>
    /// <param name="message">The email message DTO.</param>
    /// <returns>A populated MimeMessage object.</returns>
    internal MimeMessage CreateMimeMessage(EmailMessageDto message)
    {
        MailboxAddress sender = new(settings.DefaultFromName, settings.DefaultFromAddress);

        // By default, the message ID would contain the name of this computer.
        MimeMessage mail = new() { MessageId = MimeUtils.GenerateMessageId(sender.Domain) };
        mail.From.Add(sender);
        mail.To.Add(new MailboxAddress(message.To.DisplayName ?? string.Empty, message.To.Address));
        
        mail.Subject = message.Subject;
        mail.Headers.Add("X-Mailer", settings.XMailer);
        mail.ReplyTo.Add(new MailboxAddress(settings.DefaultReplyToName, settings.DefaultReplyToAddress));

        if (!string.IsNullOrWhiteSpace(message.OneClickUnsubscribeUrl))
        {
            // RFC 2369 and RFC 8058: mail clients show their own unsubscribe button, which sends a POST request to this URL.
            mail.Headers.Add(HeaderId.ListUnsubscribe, $"<{message.OneClickUnsubscribeUrl}>");
            mail.Headers.Add(HeaderId.ListUnsubscribePost, "List-Unsubscribe=One-Click");
        }

        var builder = new BodyBuilder
        {
            HtmlBody = message.Body
        };

        if (message.Attachments is not null)
        {
            foreach (EmailAttachmentDto attachment in message.Attachments)
            {
                builder.Attachments.Add(attachment.FileName, attachment.Content, ContentType.Parse(attachment.ContentType));
            }
        }

        mail.Body = builder.ToMessageBody();

        return mail;
    }
}

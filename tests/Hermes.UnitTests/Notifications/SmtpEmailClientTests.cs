using Hermes.Application.DTOs.Email;
using Hermes.Application.Options.Email;
using Hermes.Notifications.Adapters.Outbound.Email;
using MailKit.Security;
using Microsoft.Extensions.Logging.Abstractions;
using MimeKit;
using Polly.Registry;
using Xunit;

namespace Hermes.UnitTests.Notifications;

/// <summary>
/// Contains unit tests for <see cref="SmtpEmailClient"/>. <c>WorkerMailTests</c> in the integration tests verify how the
/// worker sends mails, including its retries.
/// </summary>
public sealed class SmtpEmailClientTests
{
    private static readonly EmailBodyDto _body = new("<p>Grüße</p>", "Grüße");

    private static SmtpEmailClient CreateSut()
    {
        ResiliencePipelineRegistry<string> pipelines = new();
        pipelines.TryAddBuilder(SmtpEmailClient.PIPELINE_NAME, (_, _) => { });
        EmailOptions settings = new()
        {
            Host = "127.0.0.1",
            Port = 2525,
            DefaultFromName = "Hermes News",
            DefaultFromAddress = "news@hermes.example",
            DefaultReplyToName = "Hermes Support",
            DefaultReplyToAddress = "support@hermes.example",
            XMailer = "HermesMailer/1.0",
        };
        return new SmtpEmailClient(settings, pipelines, NullLogger<SmtpEmailClient>.Instance);
    }

    /// <summary>
    /// Tests that newsletters carry both headers for one-click unsubscribe (M15, RFC 8058), and that the link survives
    /// writing and parsing the mail. A long header could otherwise be wrapped or encoded in the middle of the link.
    /// </summary>
    [Fact]
    public void CreateMimeMessage_Should_AddOneClickUnsubscribeHeaders_When_UrlIsSet()
    {
        // Arrange
        SmtpEmailClient sut = CreateSut();
        string unsubscribeUrl = "https://api.hermes.example/api/v1/newsletter-subscriptions/unsubscribe?token=" + new string('a', 120);
        EmailMessageDto message = new(
            new EmailRecipientDto("recipient@test.dev"),
            "Newsletter",
            _body,
            OneClickUnsubscribeUrl: unsubscribeUrl);

        // Act
        using MimeMessage mail = sut.CreateMimeMessage(message);
        using MemoryStream stream = new();
        mail.WriteTo(stream);
        stream.Position = 0;
        using MimeMessage parsed = MimeMessage.Load(stream);

        // Assert
        Assert.Equal($"<{unsubscribeUrl}>", parsed.Headers[HeaderId.ListUnsubscribe]);
        Assert.Equal("List-Unsubscribe=One-Click", parsed.Headers[HeaderId.ListUnsubscribePost]);
        Assert.Contains($"<{unsubscribeUrl}>", System.Text.Encoding.ASCII.GetString(stream.ToArray()));
    }

    /// <summary>
    /// Tests that transactional mails such as verification codes have no unsubscribe headers.
    /// </summary>
    [Fact]
    public void CreateMimeMessage_Should_NotAddUnsubscribeHeaders_When_UrlIsMissing()
    {
        // Arrange
        SmtpEmailClient sut = CreateSut();
        EmailMessageDto message = new(new EmailRecipientDto("recipient@test.dev"), "Code", _body);

        // Act
        using MimeMessage mail = sut.CreateMimeMessage(message);

        // Assert
        Assert.False(mail.Headers.Contains(HeaderId.ListUnsubscribe));
        Assert.False(mail.Headers.Contains(HeaderId.ListUnsubscribePost));
    }

    /// <summary>
    /// Tests that <see cref="SmtpEmailClient.SendAsync"/> respects an already-cancelled cancellation token
    /// without initiating SMTP network connections.
    /// </summary>
    [Fact]
    public async Task SendAsync_Should_ThrowOperationCanceledException_WhenCancellationTokenAlreadyCancelled()
    {
        // Arrange
        SmtpEmailClient sut = CreateSut();
        using CancellationTokenSource cts = new();
        cts.Cancel();

        EmailMessageDto message = new(
            To: new EmailRecipientDto("recipient@test.dev", "Recipient"),
            Subject: "Test Subject",
            Body: _body);

        // Act & Assert
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => sut.SendAsync(message, cts.Token));
    }

    /// <summary>
    /// Tests that the message ID contains the domain of the sender and not the name of this computer (L35). Each mail has
    /// its own ID.
    /// </summary>
    [Fact]
    public void CreateMimeMessage_Should_NotRevealComputerName()
    {
        EmailMessageDto message = new(new EmailRecipientDto("recipient@test.dev"), "Code", _body);
        SmtpEmailClient sut = CreateSut();

        using MimeMessage first = sut.CreateMimeMessage(message);
        using MimeMessage second = sut.CreateMimeMessage(message);

        Assert.EndsWith("@hermes.example", first.MessageId);
        Assert.NotEqual(first.MessageId, second.MessageId);
        Assert.DoesNotContain(Environment.MachineName, first.ToString(), StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Tests that the mail contains the plain text before the HTML. Mail programs show the last format that they support.
    /// </summary>
    [Fact]
    public void CreateMimeMessage_Should_AddTextBeforeHtml()
    {
        EmailMessageDto message = new(new EmailRecipientDto("recipient@test.dev"), "Code", _body);

        using MimeMessage mail = CreateSut().CreateMimeMessage(message);

        MultipartAlternative formats = Assert.IsType<MultipartAlternative>(mail.Body);
        Assert.Equal(
            [("text/plain", _body.Text), ("text/html", _body.Html)],
            formats.Cast<TextPart>().Select(part => (part.ContentType.MimeType, part.Text)));
    }

    /// <summary>
    /// Tests that the mail contains attachments.
    /// </summary>
    [Fact]
    public void CreateMimeMessage_Should_AddAttachments()
    {
        // Arrange
        using MemoryStream content = new([1, 2, 3, 4]);
        EmailMessageDto message = new(
            new EmailRecipientDto("recipient@test.dev"),
            "Report",
            _body,
            Attachments: [new EmailAttachmentDto("report.pdf", content, "application/pdf")]);

        // Act
        using MimeMessage mail = CreateSut().CreateMimeMessage(message);

        // Assert
        MimePart attachment = Assert.IsType<MimePart>(Assert.Single(mail.Attachments));
        using MemoryStream decoded = new();
        attachment.Content!.DecodeTo(decoded);
        Assert.Equal(("report.pdf", "application/pdf"), (attachment.FileName, attachment.ContentType.MimeType));
        Assert.Equal([1, 2, 3, 4], decoded.ToArray());
    }

    /// <summary>
    /// Tests that encryption is required if it is turned on (M14). <see cref="SecureSocketOptions.Auto"/> and
    /// <see cref="SecureSocketOptions.StartTlsWhenAvailable"/> would continue without it if the server seems not to support it.
    /// </summary>
    [Theory]
    [InlineData(false, 25, SecureSocketOptions.None)]
    [InlineData(false, 465, SecureSocketOptions.None)]
    [InlineData(true, 25, SecureSocketOptions.StartTls)]
    [InlineData(true, 587, SecureSocketOptions.StartTls)]
    [InlineData(true, 465, SecureSocketOptions.SslOnConnect)]
    public void GetEncryption_Should_RequireEncryption_When_ItIsTurnedOn(bool enableSsl, int port, SecureSocketOptions expected) =>
        Assert.Equal(expected, SmtpEmailClient.GetEncryption(new EmailOptions { EnableSsl = enableSsl, Port = port }));
}

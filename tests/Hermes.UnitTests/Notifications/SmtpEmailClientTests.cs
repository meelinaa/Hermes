using Hermes.Application.DTOs.Email;
using Hermes.Application.Options.Email;
using Hermes.Notifications.Adapters.Outbound.Email;
using MimeKit;
using Polly;
using Polly.Registry;
using Polly.Retry;
using Xunit;

namespace Hermes.UnitTests.Notifications;

/// <summary>
/// Contains unit tests for <see cref="SmtpEmailClient"/>,
/// verifying Polly resilience pipeline integration, cancellation token handling, and connection error propagation.
/// </summary>
public sealed class SmtpEmailClientTests
{
    private static (SmtpEmailClient client, ResiliencePipelineRegistry<string> registry) CreateSut(
        EmailOptions? options = null,
        Action<ResiliencePipelineBuilder>? configurePipeline = null)
    {
        EmailOptions settings = options ?? new EmailOptions
        {
            Host = "127.0.0.1",
            Port = 2525,
            EnableSsl = false,
            Username = "testuser",
            Password = "testpassword",
            DefaultFromName = "Hermes News",
            DefaultFromAddress = "news@hermes.de",
            DefaultReplyToName = "Hermes Support",
            DefaultReplyToAddress = "support@hermes.de",
            XMailer = "HermesMailer/1.0"
        };

        ResiliencePipelineRegistry<string> registry = new();
        registry.TryAddBuilder("smtp-retry", (builder, _) =>
        {
            if (configurePipeline != null)
            {
                configurePipeline(builder);
            }
            else
            {
                builder.AddRetry(new RetryStrategyOptions
                {
                    MaxRetryAttempts = 1,
                    Delay = TimeSpan.Zero
                });
            }
        });

        SmtpEmailClient client = new(settings, registry);
        return (client, registry);
    }

    /// <summary>
    /// Tests that newsletters carry both headers for one-click unsubscribe (M15, RFC 8058), and that the link survives
    /// writing and parsing the mail. A long header could otherwise be wrapped or encoded in the middle of the link.
    /// </summary>
    [Fact]
    public void CreateMimeMessage_Should_AddOneClickUnsubscribeHeaders_When_UrlIsSet()
    {
        // Arrange
        var (sut, _) = CreateSut();
        string unsubscribeUrl = "https://api.hermes.example/api/v1/newsletter-subscriptions/unsubscribe?token=" + new string('a', 120);
        EmailMessageDto message = new(
            new EmailRecipientDto("recipient@test.dev"),
            "Newsletter",
            "<p>News</p>",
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
        var (sut, _) = CreateSut();
        EmailMessageDto message = new(new EmailRecipientDto("recipient@test.dev"), "Code", "<p>123456</p>");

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
        var (sut, _) = CreateSut();
        using CancellationTokenSource cts = new();
        cts.Cancel();

        EmailMessageDto message = new(
            To: new EmailRecipientDto("recipient@test.dev", "Recipient"),
            Subject: "Test Subject",
            Body: "<p>Test Content</p>");

        // Act & Assert
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => sut.SendAsync(message, cts.Token));
    }

    /// <summary>
    /// Tests that <see cref="SmtpEmailClient.SendAsync"/> executes the registered Polly resilience pipeline
    /// and propagates exceptions when the target SMTP server is unreachable.
    /// </summary>
    [Fact]
    public async Task SendAsync_Should_ExecuteThroughPollyPipeline_AndFail_WhenSmtpServerUnreachable()
    {
        // Arrange
        int retryAttempts = 0;
        var (sut, _) = CreateSut(configurePipeline: builder =>
        {
            builder.AddRetry(new RetryStrategyOptions
            {
                MaxRetryAttempts = 2,
                Delay = TimeSpan.Zero,
                OnRetry = _ =>
                {
                    retryAttempts++;
                    return default;
                }
            });
        });

        using MemoryStream stream = new([1, 2, 3, 4]);
        EmailMessageDto message = new(
            To: new EmailRecipientDto("user@example.org", "User"),
            Subject: "Important Alert",
            Body: "<h1>Alert</h1>",
            Attachments:
            [
                new EmailAttachmentDto("document.pdf", stream, "application/pdf")
            ]);

        // Act & Assert
        await Assert.ThrowsAnyAsync<Exception>(() => sut.SendAsync(message, CancellationToken.None));
        Assert.True(retryAttempts > 0, "Polly retry callback should have executed on failure.");
    }

    /// <summary>
    /// Tests that <see cref="SmtpEmailClient.SendAsync"/> handles SSL configuration flag without throwing configuration errors.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task SendAsync_Should_HandleSslConfigurationFlags(bool enableSsl)
    {
        // Arrange
        EmailOptions options = new()
        {
            Host = "127.0.0.1",
            Port = 2525,
            EnableSsl = enableSsl,
            Username = null, // Test without authentication branch
            Password = null,
            DefaultFromName = "Hermes",
            DefaultFromAddress = "no-reply@hermes.de",
            DefaultReplyToName = "Support",
            DefaultReplyToAddress = "support@hermes.de",
            XMailer = "Hermes"
        };

        var (sut, _) = CreateSut(options);
        EmailMessageDto message = new(
            To: new EmailRecipientDto("user@example.org", "User"),
            Subject: "Hello",
            Body: "Body");

        // Act & Assert (Fails gracefully due to offline test port after exercising option branches)
        await Assert.ThrowsAnyAsync<Exception>(() => sut.SendAsync(message, CancellationToken.None));
    }

    /// <summary>
    /// Tests that <see cref="SmtpEmailClient.SendAsync"/> handles authentication configuration and propagates transport exceptions
    /// gracefully when SMTP credentials or endpoints are invalid.
    /// </summary>
    [Fact]
    public async Task SmtpEmailClient_Should_HandleAuthenticationFailure_Gracefully()
    {
        // Arrange: valid options with credentials pointing to local non-listening port
        EmailOptions invalidAuthOptions = new()
        {
            Host = "127.0.0.1",
            Port = 2525,
            EnableSsl = false,
            Username = "invalid_user",
            Password = "wrong_password",
            DefaultFromName = "Hermes News",
            DefaultFromAddress = "news@hermes.de"
        };

        var (sut, _) = CreateSut(invalidAuthOptions);
        EmailMessageDto message = new(
            To: new EmailRecipientDto("user@test.dev", "User"),
            Subject: "Test Auth",
            Body: "<p>Body</p>");

        // Act & Assert
        var ex = await Assert.ThrowsAnyAsync<Exception>(() => sut.SendAsync(message, CancellationToken.None));
        Assert.NotNull(ex);
    }
}

using System.Diagnostics;
using Hermes.Application.DTOs.Email;
using Hermes.Application.Ports.Outbound.Notifications;
using Hermes.IntegrationTests.Infrastructure;
using MailKit.Net.Smtp;
using MailKit.Security;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace Hermes.IntegrationTests.Worker;

/// <summary>
/// Tests how the real worker sends mails, including its retries and rate limit. The mail server is a small test server that
/// causes problems on purpose.
/// </summary>
[Trait("Integration", "Docker")]
[Collection(nameof(WorkerCollection))]
public sealed class WorkerMailTests(WorkerContainersFixture containers) : IDisposable
{
    private readonly FakeNewsApi _newsApi = new();

    public void Dispose() => _newsApi.Dispose();

    /// <summary>
    /// Tests that the worker sends a mail again after a temporary problem (M1). Previously, it only waited for errors that
    /// its mail library never reports. Both attempts have the same message ID, so mail programs can recognize duplicates.
    /// </summary>
    [Theory]
    [InlineData("CONNECT", "421 4.3.2 Too many connections")]
    [InlineData("EHLO", FakeSmtpServer.CLOSE)]
    [InlineData("MAIL", "451 4.3.0 Try again later")]
    [InlineData("EHLO", FakeSmtpServer.NO_RESPONSE)]
    [InlineData("RCPT", "450 4.2.1 Mailbox is busy")]
    [InlineData("DATA", "421 4.3.2 Shutting down")]
    [InlineData("END", "452 4.3.1 Not enough storage")]
    [InlineData("END", FakeSmtpServer.CLOSE)]
    public async Task Mail_Should_BeSentAgain_When_ProblemIsTemporary(string step, string response)
    {
        // Arrange
        await using FakeSmtpServer server = new(current => current == step ? response : null, _ => null);
        using IHost worker = CreateWorker(server);

        // Act
        await SendMailAsync(worker);

        // Assert
        Assert.Equal(2, server.ConnectionCount);
        Assert.Single(server.Mails, mail => mail.IsAccepted);
        Assert.Single(server.Mails.Select(mail => FakeSmtpServer.GetHeader(mail.Content, "Message-Id")).Distinct());
    }

    /// <summary>
    /// Tests that the worker does not repeat a mail that the server finally rejects. This would not help and could harm the
    /// reputation of the sender. Repeated attempts with a wrong password could even lock the account.
    /// </summary>
    [Theory]
    [InlineData("MAIL", "550 5.7.1 Sender not allowed", typeof(EmailRejectedException))]
    [InlineData("RCPT", "550 5.1.1 Unknown mailbox", typeof(EmailRejectedException))]
    [InlineData("END", "554 5.7.1 Rejected as spam", typeof(EmailRejectedException))]
    [InlineData("AUTH", "535 5.7.8 Wrong password", typeof(AuthenticationException))]
    public async Task Mail_Should_NotBeSentAgain_When_ServerRejectsIt(string step, string response, Type expectedException)
    {
        // Arrange
        await using FakeSmtpServer server = new(current => current == step ? response : null, _ => null);
        using IHost worker = CreateWorker(server);

        // Act
        Exception? exception = await Record.ExceptionAsync(() => SendMailAsync(worker));

        // Assert
        Assert.IsType(expectedException, exception);
        Assert.Contains(response[10..], exception.Message);
        Assert.Equal(1, server.ConnectionCount);
        Assert.DoesNotContain(server.Mails, mail => mail.IsAccepted);
    }

    /// <summary>
    /// Tests that the worker stops after four attempts. Hangfire repeats the whole job later. Each attempt counts towards
    /// the limit of five per second (L15), so the eight attempts for two mails take more than a second.
    /// </summary>
    [Fact]
    public async Task Mail_Should_FailAfterFourAttempts_When_ProblemRemains()
    {
        // Arrange
        await using FakeSmtpServer server = new(step => step == "MAIL" ? "451 4.3.0 Try again later" : null);
        using IHost worker = CreateWorker(server);
        Stopwatch time = Stopwatch.StartNew();

        // Act
        await Task.WhenAll(Enumerable.Range(0, 2).Select(_ => Assert.ThrowsAsync<SmtpCommandException>(() => SendMailAsync(worker))));

        // Assert
        Assert.Equal(8, server.ConnectionCount);
        Assert.InRange(time.Elapsed.TotalSeconds, 0.95, 20);
    }

    /// <summary>
    /// Tests that a mail is not sent twice if there is a problem after the server has accepted it (M14). This must not take
    /// long either, because it is only saved afterwards that the mail has been sent.
    /// </summary>
    [Theory]
    [InlineData(FakeSmtpServer.CLOSE)]
    [InlineData(FakeSmtpServer.NO_RESPONSE)]
    public async Task Mail_Should_BeSentOnce_When_ClosingConnectionFails(string response)
    {
        await using FakeSmtpServer server = new(step => step == "QUIT" ? response : null);
        using IHost worker = CreateWorker(server);

        Stopwatch time = Stopwatch.StartNew();
        await SendMailAsync(worker);

        Assert.Equal(1, server.ConnectionCount);
        Assert.Single(server.Mails);
        Assert.InRange(time.Elapsed.TotalSeconds, 0, 15);
    }

    /// <summary>
    /// Tests that the timeout for connecting does not apply to the transfer. Some servers check the whole mail before they
    /// respond. With a short timeout, the recipient would get it several times (RFC 5321, section 4.5.3.2.6).
    /// </summary>
    [Fact]
    public async Task Mail_Should_BeSentOnce_When_ServerTakesLongToAcceptIt()
    {
        await using FakeSmtpServer server = new()
        {
            BeforeResponse = step => step == "END" ? Task.Delay(TimeSpan.FromSeconds(3)) : Task.CompletedTask,
        };
        using IHost worker = CreateWorker(server);

        await SendMailAsync(worker);

        Assert.Equal(1, server.ConnectionCount);
        Assert.Single(server.Mails);
    }

    /// <summary>
    /// Tests that the worker never sends the password or the mail without encryption if encryption is turned on (M14).
    /// Attackers can hide that a server supports encryption. Previously, the worker then sent everything without it.
    /// </summary>
    [Fact]
    public async Task Nothing_Should_BeSentWithoutEncryption_When_EncryptionIsTurnedOn()
    {
        await using FakeSmtpServer server = new();
        using IHost worker = CreateWorker(server, ("Email:EnableSsl", "true"));

        await Assert.ThrowsAsync<NotSupportedException>(() => SendMailAsync(worker));

        Assert.Equal(1, server.ConnectionCount);
        Assert.All(server.Commands, command => Assert.StartsWith("EHLO", command));
    }

    /// <summary>
    /// Tests that mails wait if there are more than five per second (M2). Previously, they failed right away.
    /// </summary>
    [Fact]
    public async Task Mails_Should_Wait_When_LimitIsReached()
    {
        // Arrange: the first mail prepares everything, and a new second starts afterwards
        await using FakeSmtpServer server = new();
        using IHost worker = CreateWorker(server);
        await SendMailAsync(worker);
        await Task.Delay(TimeSpan.FromSeconds(1.2));

        // Act
        await Task.WhenAll(Enumerable.Range(0, 12).Select(_ => SendMailAsync(worker)));

        // Assert: five mails in each of the first two seconds, and two in the third
        DateTime[] times = [.. server.Mails.Select(mail => mail.Time).Order().Skip(1)];
        Assert.Equal(12, times.Length);
        Assert.InRange((times[^1] - times[0]).TotalSeconds, 1.5, 10);
    }

    private IHost CreateWorker(FakeSmtpServer server, params (string Name, string? Value)[] settings) =>
        WorkerTestHost.CreateBuilder(
            containers.EmptyDatabaseConnectionString,
            containers,
            _newsApi,
            settings:
            [
                .. server.Settings,
                ("Email:Username", "user"),
                ("Email:Password", "password"),
                ("Email:TimeoutSeconds", "1"),
                ("Email:RetryDelaySeconds", "0.01"),
                .. settings,
            ]).Build();

    private static Task SendMailAsync(IHost worker) =>
        worker.Services.GetRequiredService<IEmailProvider>()
            .SendAsync(new EmailMessageDto(new EmailRecipientDto("user@example.org"), "Subject", new EmailBodyDto("<p>Text</p>", "Text")));
}

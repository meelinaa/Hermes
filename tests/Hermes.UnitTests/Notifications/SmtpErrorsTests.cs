using System.Net.Sockets;
using Hermes.Notifications.Adapters.Outbound.Email;
using MailKit.Net.Smtp;
using MailKit.Security;
using Polly.Timeout;
using Xunit;

namespace Hermes.UnitTests.Notifications;

/// <summary>
/// Verifies after which errors mails are sent again (M1).
/// </summary>
public sealed class SmtpErrorsTests
{
    /// <summary>
    /// Tests that codes from 400 to 499 are temporary and codes from 500 to 599 are final (RFC 5321). Other codes are
    /// unexpected, so they are neither.
    /// </summary>
    [Theory]
    [InlineData(354, false, false)]
    [InlineData(400, true, false)]
    [InlineData(421, true, false)]
    [InlineData(499, true, false)]
    [InlineData(500, false, true)]
    [InlineData(554, false, true)]
    [InlineData(599, false, true)]
    [InlineData(600, false, false)]
    public void ResponseCode_Should_DecideAboutRetry(int code, bool isTemporary, bool isFinal)
    {
        SmtpCommandException exception = new(SmtpErrorCode.UnexpectedStatusCode, (SmtpStatusCode)code, "Response");

        Assert.Equal((isTemporary, isFinal), (SmtpErrors.IsTemporary(exception), SmtpErrors.IsFinal(exception)));
    }

    /// <summary>
    /// Tests that connection problems are temporary. Wrong passwords, problems with encryption, canceled operations, and
    /// the time limit for all attempts are not.
    /// </summary>
    [Fact]
    public void OnlyConnectionProblems_Should_BeTemporary()
    {
        Assert.All<Exception>(
            [new SocketException(), new IOException(), new SmtpProtocolException("Disconnected"), new TimeoutException()],
            exception => Assert.True(SmtpErrors.IsTemporary(exception), exception.GetType().Name));
        Assert.All<Exception>(
            [
                new AuthenticationException("Wrong password"),
                new SslHandshakeException("Invalid certificate"),
                new NotSupportedException("No encryption"),
                new OperationCanceledException(),
                new TimeoutRejectedException(),
            ],
            exception => Assert.False(SmtpErrors.IsTemporary(exception), exception.GetType().Name));
    }
}

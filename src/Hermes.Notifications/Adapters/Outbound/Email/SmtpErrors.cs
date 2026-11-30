using System.Net.Sockets;
using MailKit.Net.Smtp;

namespace Hermes.Notifications.Adapters.Outbound.Email;

/// <summary>
/// Decides whether it helps to send a mail again after an error.
/// </summary>
public static class SmtpErrors
{
    /// <summary>
    /// Returns whether the problem may be gone in a few seconds. This includes connection problems and codes from 400 to 499,
    /// with which servers report temporary problems (RFC 5321, section 4.2.1). It does not include a wrong password, because
    /// repeated attempts could lock the account.
    /// </summary>
    public static bool IsTemporary(Exception exception) => exception switch
    {
        SmtpCommandException command => (int)command.StatusCode is >= 400 and < 500,
        SmtpProtocolException or SocketException or IOException or TimeoutException => true,
        _ => false,
    };

    /// <summary>
    /// Returns whether the server finally rejected the mail. It reports this with codes from 500 to 599.
    /// </summary>
    public static bool IsFinal(SmtpCommandException exception) => (int)exception.StatusCode is >= 500 and < 600;
}

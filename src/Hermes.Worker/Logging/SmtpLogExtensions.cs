
namespace Hermes.Worker.Logging;

/// <summary>
/// Log messages about the settings for the mail server.
/// </summary>
public static partial class SmtpLogExtensions
{
    [LoggerMessage(EventId = 1, Level = LogLevel.Information, Message = "SMTP: {Host}:{Port} (SSL={Ssl}), From={From}")]
    public static partial void LogSmtpInfo(this ILogger logger, string host, int port, bool ssl, string from);

    [LoggerMessage(
        EventId = 2,
        Level = LogLevel.Warning,
        Message = "The password for the mail server and all mails are sent without encryption. Set Email:EnableSsl to true.")]
    public static partial void LogSmtpWithoutEncryption(this ILogger logger);
}

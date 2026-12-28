namespace Hermes.Worker.Hosting;

/// <summary>
/// Logs the settings for the mail server.
/// </summary>
public static class SmtpSettingsLogHostExtensions
{
    /// <summary>
    /// Logs the settings for the mail server on startup, so mistakes are easy to find.
    /// </summary>
    /// <param name="host">The worker.</param>
    public static void LogSmtpDevHints(this IHost host)
    {
        ILogger logger = host.Services.GetRequiredService<ILoggerFactory>().CreateLogger("Hermes.Worker");
        EmailOptions smtp = host.Services.GetRequiredService<EmailOptions>();
        logger.LogSmtpInfo(smtp.Host, smtp.Port, smtp.EnableSsl, smtp.DefaultFromAddress);
        if (!smtp.EnableSsl && !string.IsNullOrWhiteSpace(smtp.Username))
            logger.LogSmtpWithoutEncryption();
    }
}

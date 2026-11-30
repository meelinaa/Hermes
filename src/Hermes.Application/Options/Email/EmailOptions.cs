using System.ComponentModel.DataAnnotations;

namespace Hermes.Application.Options.Email;

/// <summary>
/// Configuration options for outbound email SMTP delivery.
/// </summary>
public sealed class EmailOptions
{
    public const string SECTION_NAME = "Email";

    /// <summary>
    /// How long the transfer of a mail may take in total. Some servers check the whole mail before they respond. If the
    /// worker stopped waiting too early, it would send the mail again although the server has accepted it. Therefore,
    /// RFC 5321 (section 4.5.3.2.6) recommends even more time, but then another job could send the same newsletter.
    /// </summary>
    public static readonly TimeSpan MaxTransferTime = TimeSpan.FromMinutes(2);

    [Required(ErrorMessage = "Host is required.")]
    public string Host { get; set; } = null!;

    [Range(1, 65535, ErrorMessage = "Port must be between 1 and 65535.")]
    public int Port { get; set; }

    /// <summary>
    /// Whether the connection must be encrypted. The password and the mails would otherwise be readable on their way.
    /// </summary>
    public bool EnableSsl { get; set; }

    /// <summary>
    /// The longest wait for each response of the mail server when connecting and signing in. The transfer of a mail has its
    /// own limit, <see cref="MaxTransferTime"/>.
    /// </summary>
    [Range(1, 60)]
    public int TimeoutSeconds { get; set; } = 20;

    /// <summary>
    /// How long to wait after a temporary problem. The time doubles with each of the three further attempts.
    /// </summary>
    [Range(0, 10)]
    public double RetryDelaySeconds { get; set; } = 2;

    public string? Username { get; set; }

    public string? Password { get; set; }

    [Required]
    [EmailAddress]
    public string DefaultFromAddress { get; set; } = null!;

    [Required]
    public string DefaultFromName { get; set; } = null!;

    [Required]
    [EmailAddress]
    public string DefaultReplyToAddress { get; set; } = null!;

    [Required]
    public string DefaultReplyToName { get; set; } = null!;

    [Required]
    public string XMailer { get; set; } = null!;
}

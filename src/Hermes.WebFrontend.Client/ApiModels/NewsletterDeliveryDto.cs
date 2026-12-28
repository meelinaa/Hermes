namespace Hermes.WebFrontend.Client.ApiModels;

/// <summary>
/// One planned delivery of a newsletter and what became of it.
/// </summary>
public sealed class NewsletterDeliveryDto
{
    /// <summary>Gets or sets the planned time in UTC.</summary>
    public DateTime ScheduledAtUtc { get; set; }

    /// <summary>Gets or sets when the mail was sent, in UTC.</summary>
    public DateTime? SentAtUtc { get; set; }

    /// <summary>Gets or sets "Sent", "Skipped", "Failed", or "Pending".</summary>
    public string Status { get; set; } = string.Empty;

    /// <summary>Gets or sets how many attempts failed.</summary>
    public int FailedAttempts { get; set; }
}

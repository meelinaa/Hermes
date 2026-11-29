using System.ComponentModel.DataAnnotations;

namespace Hermes.Application.Options.Newsletter;

/// <summary>
/// Configuration options for newsletter dispatch scheduling and timezone evaluation.
/// </summary>
public sealed class NewsletterOptions
{
    public const string SECTION_NAME = "Newsletter";

    public string? SchedulingNote { get; set; }

    [Required]
    public string TimeZoneId { get; set; } = null!;

    /// <summary>
    /// How late a missed digest slot may still be delivered (e.g. after a worker restart or deploy).
    /// Older slots are skipped and rescheduled to the next regular occurrence instead of sending a stale digest.
    /// </summary>
    [Range(0, 1440)]
    public int MaxCatchUpMinutes { get; set; } = 60;
}

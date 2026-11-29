using System.ComponentModel.DataAnnotations;

namespace Hermes.Application.Options.Newsletter;

/// <summary>
/// Configuration options for newsletter dispatch scheduling and timezone evaluation.
/// </summary>
public sealed class NewsletterOptions : IValidatableObject
{
    public const string SECTION_NAME = "Newsletter";

    public string? SchedulingNote { get; set; }

    /// <summary>
    /// The time zone of the send times and of the date in newsletters (IANA ID). The API and the worker need the same value.
    /// </summary>
    [Required]
    public string TimeZoneId { get; set; } = "Europe/Berlin";

    /// <summary>
    /// How late a missed digest slot may still be delivered (e.g. after a worker restart or deploy).
    /// Older slots are skipped and rescheduled to the next regular occurrence instead of sending a stale digest.
    /// </summary>
    [Range(0, 1440)]
    public int MaxCatchUpMinutes { get; set; } = 60;

    /// <summary>
    /// Returns the time zone. There is no fallback to the time zone of the computer, because the API and the worker could
    /// then use different ones.
    /// </summary>
    /// <exception cref="TimeZoneNotFoundException">The ID is unknown. Hosts check this on startup.</exception>
    public TimeZoneInfo GetTimeZone() => TimeZoneInfo.FindSystemTimeZoneById(TimeZoneId);

    /// <inheritdoc />
    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        if (!TimeZoneInfo.TryFindSystemTimeZoneById(TimeZoneId, out _))
            yield return new ValidationResult($"Newsletter:TimeZoneId '{TimeZoneId}' is not a known time zone.", [nameof(TimeZoneId)]);
    }
}

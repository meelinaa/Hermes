namespace Hermes.WebFrontend.Client.ViewModels;

/// <summary>
/// One line of the delivery history, in the time zone of the browser.
/// </summary>
/// <param name="Status">What became of the delivery, e.g. "Verschickt".</param>
/// <param name="Tone">"sent", "skipped", "failed", or "pending", for the color of the line.</param>
/// <param name="When">The planned time, e.g. "Mo, 07.12.2026, 08:00".</param>
/// <param name="MachineTime">The planned time for the <c>datetime</c> attribute, in UTC.</param>
/// <param name="Detail">More about it, or <see langword="null"/>.</param>
public sealed record NewsletterDeliveryRow(string Status, string Tone, string When, string MachineTime, string? Detail)
{
    /// <summary>
    /// Describes a delivery.
    /// </summary>
    /// <param name="delivery">The delivery from the API.</param>
    /// <param name="timeZone">The time zone of the browser.</param>
    /// <returns>The line.</returns>
    public static NewsletterDeliveryRow Create(NewsletterDeliveryDto delivery, TimeZoneInfo timeZone)
    {
        ArgumentNullException.ThrowIfNull(delivery);
        ArgumentNullException.ThrowIfNull(timeZone);

        DateTime scheduledUtc = DateTime.SpecifyKind(delivery.ScheduledAtUtc, DateTimeKind.Utc);
        DateTime scheduled = TimeZoneInfo.ConvertTimeFromUtc(scheduledUtc, timeZone);
        string when = $"{NewsLabels.ShortWeekday(scheduled.DayOfWeek)}, {scheduled.ToString(Texts.DeliveryDateFormat, CultureInfo.InvariantCulture)}";
        string machineTime = scheduledUtc.ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture);
        string attempts = delivery.FailedAttempts == 1
            ? Texts.DeliveryAttempt
            : Texts.DeliveryAttempts.With(delivery.FailedAttempts);

        return delivery.Status switch
        {
            "Sent" => new(Texts.DeliverySent, "sent", when, machineTime, DescribeSending(delivery, timeZone, attempts)),
            "Skipped" => new(Texts.DeliverySkipped, "skipped", when, machineTime,
                Texts.DeliverySkippedDetail),
            "Failed" => new(Texts.DeliveryFailed, "failed", when, machineTime,
                Texts.DeliveryFailedDetail.With(attempts)),
            "Pending" when delivery.FailedAttempts > 0 => new(Texts.DeliveryRetrying, "pending", when, machineTime,
                delivery.FailedAttempts == 1
                    ? Texts.DeliveryRetryingOnceDetail
                    : Texts.DeliveryRetryingDetail.With(delivery.FailedAttempts)),
            "Pending" => new(Texts.DeliveryPending, "pending", when, machineTime, null),
            _ => new(Texts.DeliveryUnknown, "pending", when, machineTime, null),
        };
    }

    private static string? DescribeSending(NewsletterDeliveryDto delivery, TimeZoneInfo timeZone, string attempts)
    {
        string? sentAt = delivery.SentAtUtc is { } sentUtc
            ? TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(sentUtc, DateTimeKind.Utc), timeZone).ToString("HH:mm", CultureInfo.InvariantCulture)
            : null;
        return (sentAt, delivery.FailedAttempts) switch
        {
            (null, 0) => null,
            (null, _) => Texts.DeliverySentAfter.With(attempts),
            (_, 0) => Texts.DeliverySentAt.With(sentAt),
            _ => Texts.DeliverySentAtAfter.With(sentAt, attempts),
        };
    }
}

using System.Globalization;
using Hermes.WebFrontend.Client.ApiModels;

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
        string when = $"{NewsletterPoster.ShortDay(scheduled.DayOfWeek)}, {scheduled.ToString("dd.MM.yyyy, HH:mm", CultureInfo.InvariantCulture)}";
        string machineTime = scheduledUtc.ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture);
        string attempts = delivery.FailedAttempts == 1
            ? "1 Fehlversuch"
            : delivery.FailedAttempts.ToString(CultureInfo.InvariantCulture) + " Fehlversuchen";

        return delivery.Status switch
        {
            "Sent" => new("Verschickt", "sent", when, machineTime, DescribeSending(delivery, timeZone, attempts)),
            "Skipped" => new("Nichts verschickt", "skipped", when, machineTime,
                "Es gab keine passenden Artikel, der Newsletter war pausiert, oder die Adresse war nicht bestätigt."),
            "Failed" => new("Fehlgeschlagen", "failed", when, machineTime,
                $"Nach {attempts} nicht verschickt."),
            "Pending" when delivery.FailedAttempts > 0 => new("Wird wiederholt", "pending", when, machineTime,
                delivery.FailedAttempts == 1
                    ? "Ein Versuch ist fehlgeschlagen. Der nächste folgt automatisch."
                    : delivery.FailedAttempts.ToString(CultureInfo.InvariantCulture) + " Versuche sind fehlgeschlagen. Der nächste folgt automatisch."),
            "Pending" => new("Läuft", "pending", when, machineTime, null),
            _ => new("Unbekannt", "pending", when, machineTime, null),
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
            (null, _) => $"Nach {attempts}.",
            (_, 0) => $"Um {sentAt} verschickt.",
            _ => $"Um {sentAt} verschickt, nach {attempts}.",
        };
    }
}

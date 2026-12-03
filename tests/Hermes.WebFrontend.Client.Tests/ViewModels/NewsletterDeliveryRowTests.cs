using Hermes.WebFrontend.Client.ApiModels;
using Hermes.WebFrontend.Client.ViewModels;
using Xunit;

namespace Hermes.WebFrontend.Client.Tests.ViewModels;

/// <summary>
/// The lines of the delivery history (<see cref="NewsletterDeliveryRow"/>).
/// </summary>
public sealed class NewsletterDeliveryRowTests
{
    private static readonly TimeZoneInfo Berlin = TimeZoneInfo.FindSystemTimeZoneById("Europe/Berlin");

    [Theory]
    [InlineData("Sent", "2026-12-07T07:00:12Z", 0, "Verschickt", "sent", "Um 08:00 verschickt.")]
    [InlineData("Sent", "2026-12-07T07:01:00Z", 1, "Verschickt", "sent", "Um 08:01 verschickt, nach 1 Fehlversuch.")]
    [InlineData("Sent", "2026-12-07T07:01:00Z", 2, "Verschickt", "sent", "Um 08:01 verschickt, nach 2 Fehlversuchen.")]
    [InlineData("Sent", null, 0, "Verschickt", "sent", null)]
    [InlineData("Sent", null, 2, "Verschickt", "sent", "Nach 2 Fehlversuchen.")]
    [InlineData("Skipped", null, 0, "Nichts verschickt", "skipped", "Es gab keine passenden Artikel, der Newsletter war pausiert, oder die Adresse war nicht bestätigt.")]
    [InlineData("Failed", null, 1, "Fehlgeschlagen", "failed", "Nach 1 Fehlversuch nicht verschickt.")]
    [InlineData("Failed", null, 3, "Fehlgeschlagen", "failed", "Nach 3 Fehlversuchen nicht verschickt.")]
    [InlineData("Pending", null, 0, "Läuft", "pending", null)]
    [InlineData("Pending", null, 1, "Wird wiederholt", "pending", "Ein Versuch ist fehlgeschlagen. Der nächste folgt automatisch.")]
    [InlineData("Pending", null, 2, "Wird wiederholt", "pending", "2 Versuche sind fehlgeschlagen. Der nächste folgt automatisch.")]
    [InlineData("Later", null, 0, "Unbekannt", "pending", null)]
    public void Create_Should_DescribeResult(string status, string? sentAtUtc, int failedAttempts, string text, string tone, string? detail)
    {
        // Arrange
        NewsletterDeliveryDto delivery = new()
        {
            ScheduledAtUtc = new DateTime(2026, 12, 7, 7, 0, 0, DateTimeKind.Utc),
            SentAtUtc = sentAtUtc is null ? null : DateTime.Parse(sentAtUtc, System.Globalization.CultureInfo.InvariantCulture).ToUniversalTime(),
            Status = status,
            FailedAttempts = failedAttempts,
        };

        // Act
        NewsletterDeliveryRow row = NewsletterDeliveryRow.Create(delivery, Berlin);

        // Assert
        Assert.Equal(new NewsletterDeliveryRow(text, tone, "Mo, 07.12.2026, 08:00", "2026-12-07T07:00:00Z", detail), row);
    }

    /// <summary>
    /// The day and the time are those of the browser. In Berlin, 23:30 UTC is already the next day.
    /// </summary>
    [Fact]
    public void Create_Should_UseTimeZoneOfBrowser()
    {
        // Arrange
        NewsletterDeliveryDto delivery = new() { ScheduledAtUtc = new DateTime(2026, 12, 7, 23, 30, 0, DateTimeKind.Unspecified), Status = "Pending" };

        // Act
        NewsletterDeliveryRow row = NewsletterDeliveryRow.Create(delivery, Berlin);

        // Assert
        Assert.Equal(("Di, 08.12.2026, 00:30", "2026-12-07T23:30:00Z"), (row.When, row.MachineTime));
    }
}

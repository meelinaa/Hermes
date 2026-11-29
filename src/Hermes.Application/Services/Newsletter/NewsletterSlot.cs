namespace Hermes.Application.Services.Newsletter;

/// <summary>
/// Newsletters are sent at full minutes. A slot is the start of such a minute in UTC. Local times are not suitable, because
/// the hour before winter time starts occurs twice.
/// </summary>
internal static class NewsletterSlot
{
    /// <summary>
    /// Returns the slot that contains a point in time.
    /// </summary>
    /// <param name="utc">The point in time in UTC.</param>
    /// <returns>The start of the minute.</returns>
    public static DateTime Containing(DateTime utc) => new(utc.Ticks - (utc.Ticks % TimeSpan.TicksPerMinute), DateTimeKind.Utc);
}

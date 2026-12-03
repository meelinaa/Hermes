using System.Diagnostics.CodeAnalysis;

namespace Hermes.Domain.Services;

/// <summary>
/// Finds the time zone of a user. Users without their own time zone use the one of the server.
/// </summary>
public static class UserTimeZone
{
    /// <summary>The longest name of a time zone that is stored. The longest IANA name has 32 characters.</summary>
    public const int MAX_ID_LENGTH = 64;

    /// <summary>
    /// Returns the time zone with this name (IANA, e.g. "Europe/Berlin"), or <paramref name="fallback"/> if there is no name
    /// or the system does not know it.
    /// </summary>
    /// <param name="timeZoneId">The name stored for the user, or <see langword="null"/>.</param>
    /// <param name="fallback">The time zone of the server.</param>
    /// <returns>The time zone to use.</returns>
    public static TimeZoneInfo Resolve(string? timeZoneId, TimeZoneInfo fallback)
    {
        ArgumentNullException.ThrowIfNull(fallback);
        return TryFind(timeZoneId, out TimeZoneInfo? zone) ? zone : fallback;
    }

    /// <summary>
    /// Finds a time zone by its IANA name. Windows names (e.g. "W. Europe Standard Time") are not accepted, because browsers
    /// and Linux only know the IANA names.
    /// </summary>
    /// <param name="timeZoneId">The name, e.g. "Europe/Berlin".</param>
    /// <param name="zone">The time zone, if it was found.</param>
    /// <returns>Whether the name is a known IANA time zone.</returns>
    public static bool TryFind(string? timeZoneId, [NotNullWhen(true)] out TimeZoneInfo? zone)
    {
        zone = null;
        if (string.IsNullOrWhiteSpace(timeZoneId) || timeZoneId.Length > MAX_ID_LENGTH)
            return false;
        if (!TimeZoneInfo.TryFindSystemTimeZoneById(timeZoneId, out TimeZoneInfo? found) || !found.HasIanaId)
            return false;

        zone = found;
        return true;
    }
}

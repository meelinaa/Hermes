namespace Hermes.WebFrontend.Client.Services.TimeZones;

/// <summary>
/// The API only accepts IANA names of time zones, e.g. "Europe/Berlin". In the browser, .NET uses them anyway. Elsewhere,
/// e.g. in tests on Windows, the names are converted.
/// </summary>
public static class IanaTimeZones
{
    /// <summary>
    /// Returns the IANA name of a time zone, or <see langword="null"/> if it has none.
    /// </summary>
    public static string? GetId(TimeZoneInfo zone)
    {
        ArgumentNullException.ThrowIfNull(zone);
        if (zone.HasIanaId)
            return zone.Id;
        return TimeZoneInfo.TryConvertWindowsIdToIanaId(zone.Id, out string? ianaId) ? ianaId : null;
    }

    /// <summary>
    /// Returns the IANA names of all time zones that the system knows, sorted, plus the given ones.
    /// </summary>
    public static IReadOnlyList<string> GetAll(params string?[] alsoInclude) =>
        [
            .. TimeZoneInfo.GetSystemTimeZones()
                .Select(GetId)
                .Concat(alsoInclude)
                .OfType<string>()
                .Where(id => id.Length > 0)
                .Distinct(StringComparer.Ordinal)
                .Order(StringComparer.Ordinal)
        ];
}

namespace Hermes.Api.Validators.Users;

/// <summary>
/// The rule for time zones, also for registering.
/// </summary>
internal static class TimeZoneRules
{
    /// <summary>
    /// Requires a known IANA name, e.g. "Europe/Berlin". Windows names are not accepted.
    /// </summary>
    public static IRuleBuilderOptions<T, string?> MustBeTimeZone<T>(this IRuleBuilder<T, string?> rule) =>
        rule
            .Must(timeZone => UserTimeZone.TryFind(timeZone, out _))
            .WithMessage($"Use a known IANA time zone with at most {UserTimeZone.MAX_ID_LENGTH} characters, e.g. Europe/Berlin.");
}

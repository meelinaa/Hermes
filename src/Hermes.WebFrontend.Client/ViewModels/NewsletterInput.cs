using System.Globalization;
using Hermes.WebFrontend.Client.ApiModels;
using Hermes.WebFrontend.Client.ApiModels.Enums;

namespace Hermes.WebFrontend.Client.ViewModels;

/// <summary>
/// The checked inputs for a newsletter. The newsletter form and the dialog for saving a search both use this.
/// </summary>
/// <param name="Keywords">The keywords, or <see langword="null"/> if there are none.</param>
/// <param name="Weekdays">The weekdays in order, starting with Monday.</param>
/// <param name="Times">The times in order.</param>
public sealed record NewsletterInput(List<string>? Keywords, List<Weekdays> Weekdays, List<TimeOnly> Times)
{
    /// <summary>Browsers add the seconds if a time field allows them.</summary>
    private static readonly string[] _timeFormats = ["HH:mm", "HH:mm:ss"];

    /// <summary>
    /// Checks the inputs like the API does, but with German messages that tell the user what to change.
    /// </summary>
    /// <param name="keywords">The keywords, separated by commas or semicolons.</param>
    /// <param name="weekdays">Whether each weekday is selected.</param>
    /// <param name="times">Times like "08:30". Empty ones do not count.</param>
    /// <returns>The inputs, or a message if they are not valid.</returns>
    public static (NewsletterInput? Input, string? Error) Check(
        string keywords,
        IReadOnlyDictionary<Weekdays, bool> weekdays,
        IEnumerable<string?> times)
    {
        List<string> checkedKeywords = [.. keywords.Split([',', ';'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)];
        if (checkedKeywords.Count > NewsletterSubscriptionLimitConstants.MAX_KEYWORDS)
            return (null, $"Es sind höchstens {NewsletterSubscriptionLimitConstants.MAX_KEYWORDS} Schlagworte möglich.");

        if (checkedKeywords.Any(keyword => keyword.Length > NewsletterSubscriptionLimitConstants.MAX_KEYWORD_LENGTH))
            return (null, $"Ein Schlagwort darf höchstens {NewsletterSubscriptionLimitConstants.MAX_KEYWORD_LENGTH} Zeichen lang sein. Trenne mehrere mit Kommas.");

        List<Weekdays> checkedWeekdays = [.. weekdays.Where(day => day.Value).Select(day => day.Key).Order()];
        if (checkedWeekdays.Count == 0)
            return (null, "Wähle mindestens einen Sende-Tag aus.");

        List<TimeOnly> checkedTimes = [];
        foreach (string? time in times.Where(time => !string.IsNullOrWhiteSpace(time)))
        {
            if (!TimeOnly.TryParseExact(time, _timeFormats, CultureInfo.InvariantCulture, DateTimeStyles.None, out TimeOnly checkedTime))
                return (null, $"„{time}“ ist keine gültige Uhrzeit.");

            checkedTimes.Add(new TimeOnly(checkedTime.Hour, checkedTime.Minute));
        }

        if (checkedTimes.Count == 0)
            return (null, "Gib mindestens eine Uhrzeit an.");

        return (new NewsletterInput(checkedKeywords.Count > 0 ? checkedKeywords : null, checkedWeekdays, [.. checkedTimes.Distinct().Order()]), null);
    }
}

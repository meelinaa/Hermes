using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.RegularExpressions;
using Hermes.WebFrontend.Client.ApiModels;

namespace Hermes.WebFrontend.Client.Services.Api;

/// <summary>
/// Explains in German why a request failed. The texts of the API are English and do not tell users what they can do.
/// </summary>
public static partial class ApiResponseReader
{
    /// <summary>The inputs as the API names them, and their labels in the app.</summary>
    private static readonly Dictionary<string, string> _labels = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Name"] = "Name",
        ["Email"] = "E-Mail-Adresse",
        ["Password"] = "Passwort",
        ["CurrentPassword"] = "Aktuelles Passwort",
        ["NewPassword"] = "Neues Passwort",
        ["Code"] = "Code",
        ["TwoFactorCode"] = "Code",
        ["Keywords"] = "Schlagworte",
        ["Category"] = "Kategorien",
        ["Categories"] = "Kategorien",
        ["Languages"] = "Sprachen",
        ["Countries"] = "Länder",
        ["SendOnWeekdays"] = "Sende-Tage",
        ["SendAtTimes"] = "Sende-Zeiten",
        ["TimeZone"] = "Zeitzone"
    };

    /// <summary>
    /// Returns a message for the user and the type of the problem.
    /// </summary>
    /// <param name="response">The response of a failed request.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>A German message, and the type of the problem if the API returned one.</returns>
    public static async Task<(string Message, string? ProblemType)> ReadErrorAsync(
        HttpResponseMessage response,
        CancellationToken cancellationToken = default)
    {
        Problem? problem = null;
        try
        {
            problem = await response.Content.ReadFromJsonAsync<Problem>(cancellationToken).ConfigureAwait(false);
        }
        catch (JsonException)
        {
            // E.g. an empty response or a web page. The status code is enough for the message.
        }

        string message = GetMessage(problem?.Type, response.Headers.RetryAfter?.Delta)
            ?? GetMessage(problem?.Errors)
            ?? GetMessage(response.StatusCode, response.Headers.RetryAfter?.Delta);
        return (message, problem?.Type);
    }

    private static string? GetMessage(string? problemType, TimeSpan? retryAfter) => problemType switch
    {
        HermesApiProblemTypeConstants.WRONG_CURRENT_PASSWORD =>
            "Das Passwort ist falsch.",
        HermesApiProblemTypeConstants.EMAIL_ALREADY_EXISTS =>
            "Diese E-Mail-Adresse wird schon verwendet.",
        HermesApiProblemTypeConstants.EMAIL_ALREADY_VERIFIED =>
            "Deine E-Mail-Adresse ist schon verifiziert. Lade die Seite neu, um das zu sehen.",
        HermesApiProblemTypeConstants.EMAIL_NOT_VERIFIED =>
            "Bitte verifiziere zuerst deine E-Mail-Adresse (Menü „Benutzer“). Bis dahin kannst du Abos nur mit ausgeschaltetem E-Mail-Versand speichern.",
        HermesApiProblemTypeConstants.SUBSCRIPTION_LIMIT_REACHED =>
            "Du hast schon die maximale Anzahl an Abos. Lösche eines, um ein neues anzulegen.",
        HermesApiProblemTypeConstants.VERIFICATION_MAIL_LIMIT_REACHED =>
            $"Vor Kurzem wurde schon ein Code verschickt. Ein neuer kann {FormatWaitTime(retryAfter)} angefordert werden.",
        HermesApiProblemTypeConstants.NEWS_PREVIEW_LIMIT_REACHED =>
            $"Das Tageslimit für die Live-Suche ist erreicht. Neue Suchen sind {FormatWaitTime(retryAfter)} wieder möglich. Für Newsletter bleiben eigene Abfragen reserviert.",
        HermesApiProblemTypeConstants.NEWS_SEARCH_UNAVAILABLE =>
            "Die Live-Suche ist gerade nicht verfügbar. Bitte versuche es später noch einmal.",
        HermesApiProblemTypeConstants.NEWS_KEYWORD_REQUIRED =>
            "Gib mindestens einen Suchbegriff ein. Ohne Suchbegriff gibt es nur englische Nachrichten nach Kategorie oder aus den USA.",
        HermesApiProblemTypeConstants.PASSWORD_RESET_LINK_INVALID =>
            "Dieser Link funktioniert nicht mehr. Er gilt 60 Minuten, nur einmal und nur, wenn er aus der neuesten Mail stammt. Fordere bitte einen neuen an.",
        HermesApiProblemTypeConstants.UNSUPPORTED_NEWS_FILTER =>
            "Diese Sprache oder dieses Land wird leider nicht unterstützt. Wähle bitte etwas anderes aus.",
        HermesApiProblemTypeConstants.TWO_FACTOR_REQUIRED =>
            "Gib den Code aus deiner Authenticator-App oder einen Wiederherstellungscode ein.",
        HermesApiProblemTypeConstants.INVALID_TWO_FACTOR_CODE =>
            "Der Code stimmt nicht, ist abgelaufen oder wurde schon verwendet. Nimm den aktuellen Code aus deiner App.",
        HermesApiProblemTypeConstants.TWO_FACTOR_LOCKED =>
            $"Das waren zu viele falsche Codes. Versuche es {FormatWaitTime(retryAfter)} noch einmal.",
        HermesApiProblemTypeConstants.AUTHENTICATOR_ALREADY_ENABLED =>
            "Die Zwei-Faktor-Anmeldung ist schon eingeschaltet. Lade die Seite neu, um das zu sehen.",
        HermesApiProblemTypeConstants.AUTHENTICATOR_NOT_ENABLED =>
            "Die Zwei-Faktor-Anmeldung ist nicht eingerichtet. Lade die Seite neu und beginne von vorn.",
        _ => null
    };

    /// <summary>
    /// Names the inputs that the API rejected. Their names can also contain an index or a path, e.g. "Keywords[0]" or
    /// "$.sendAtTimes".
    /// </summary>
    private static string? GetMessage(Dictionary<string, JsonElement>? errors)
    {
        IEnumerable<string> labels = (errors?.Keys ?? Enumerable.Empty<string>())
            .Select(input => _labels.GetValueOrDefault(InputName().Match(input).Value))
            .OfType<string>()
            .Distinct();
        string text = string.Join(", ", labels);
        return text.Length > 0 ? $"Bitte prüfe diese Angaben: {text}." : null;
    }

    private static string GetMessage(HttpStatusCode status, TimeSpan? retryAfter) => status switch
    {
        HttpStatusCode.BadRequest =>
            "Bitte prüfe deine Angaben.",
        HttpStatusCode.Unauthorized =>
            "Hermes konnte deine Anmeldung nicht prüfen. Versuche es noch einmal, oder melde dich neu an.",
        HttpStatusCode.NotFound =>
            "Das gibt es nicht mehr. Vielleicht hast du es in einem anderen Tab gelöscht.",
        HttpStatusCode.TooManyRequests =>
            $"Das waren zu viele Versuche. Bitte versuche es {FormatWaitTime(retryAfter)} noch einmal.",
        HttpStatusCode.BadGateway or HttpStatusCode.ServiceUnavailable or HttpStatusCode.GatewayTimeout =>
            ConnectionProblem.MESSAGE,
        _ =>
            $"Das hat leider nicht geklappt (Fehler {(int)status}). Bitte versuche es später noch einmal."
    };

    /// <summary>
    /// Describes a wait time in German. Always rounds up, so a retry is never too early.
    /// </summary>
    /// <param name="waitTime">The wait time, if known.</param>
    /// <returns>For example "in 45 Sekunden" or "in etwa 3 Stunden".</returns>
    private static string FormatWaitTime(TimeSpan? waitTime) => waitTime switch
    {
        null => "etwas später",
        { TotalSeconds: <= 1 } => "in 1 Sekunde",
        { TotalMinutes: < 2 } time => $"in {Math.Ceiling(time.TotalSeconds)} Sekunden",
        { TotalHours: <= 2 } time => $"in etwa {Math.Ceiling(time.TotalMinutes)} Minuten",
        { } time => $"in etwa {Math.Ceiling(time.TotalHours)} Stunden"
    };

    [GeneratedRegex("[A-Za-z]+")]
    private static partial Regex InputName();

    /// <summary>An error as the API describes it (RFC 9457). The errors contain the names of the rejected inputs.</summary>
    private sealed record Problem(string? Type, Dictionary<string, JsonElement>? Errors);
}

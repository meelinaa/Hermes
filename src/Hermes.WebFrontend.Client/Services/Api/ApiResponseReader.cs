using System.Net;
using System.Text.Json;
using Hermes.WebFrontend.Client.ApiModels;

namespace Hermes.WebFrontend.Client.Services.Api;

/// <summary>
/// Utility helper for parsing RFC 7807/9457 ProblemDetails and HTTP error responses.
/// </summary>
public static class ApiResponseReader
{
    /// <summary>
    /// Reads and extracts problem details, error messages, and validation errors from an HTTP response.
    /// </summary>
    /// <param name="response">The HTTP response message to parse.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>A tuple containing error message, problem type, and validation errors.</returns>
    public static async Task<(string ErrorMessage, string? ProblemType, Dictionary<string, string[]>? ValidationErrors)> ReadErrorAsync(
        HttpResponseMessage response,
        CancellationToken cancellationToken = default)
    {
        // Neither an empty response nor the English text of the API helps the user here.
        string? unavailable = response.StatusCode is HttpStatusCode.BadGateway or HttpStatusCode.ServiceUnavailable or HttpStatusCode.GatewayTimeout
            ? "Hermes ist gerade nicht erreichbar. Bitte versuche es in ein paar Minuten noch einmal."
            : null;
        string fallback = unavailable ?? $"Anfrage fehlgeschlagen ({(int)response.StatusCode}).";

        try
        {
            using Stream stream = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
            if (stream.Length == 0)
                return (fallback, null, null);

            using JsonDocument doc = await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken).ConfigureAwait(false);
            JsonElement root = doc.RootElement;

            string? type = null;
            string? title = null;
            string? detail = null;
            Dictionary<string, string[]>? validationErrors = null;

            if (root.TryGetProperty("type", out JsonElement ty) && ty.ValueKind == JsonValueKind.String)
                type = ty.GetString();

            if (root.TryGetProperty("title", out JsonElement ti) && ti.ValueKind == JsonValueKind.String)
                title = ti.GetString();

            if (root.TryGetProperty("detail", out JsonElement d) && d.ValueKind == JsonValueKind.String)
                detail = d.GetString();

            if (root.TryGetProperty("errors", out JsonElement errs) && errs.ValueKind == JsonValueKind.Object)
            {
                validationErrors = new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase);
                foreach (JsonProperty prop in errs.EnumerateObject())
                {
                    if (prop.Value.ValueKind == JsonValueKind.Array)
                    {
                        var list = new List<string>();
                        foreach (JsonElement item in prop.Value.EnumerateArray())
                        {
                            if (item.ValueKind == JsonValueKind.String && item.GetString() is { } str)
                                list.Add(str);
                        }
                        validationErrors[prop.Name] = [.. list];
                    }
                }
            }

            string message = GetMessageForKnownProblem(type, response.Headers.RetryAfter?.Delta)
                ?? unavailable
                ?? (!string.IsNullOrWhiteSpace(detail)
                    ? detail
                    : !string.IsNullOrWhiteSpace(title)
                        ? title
                        : fallback);

            return (message, type, validationErrors);
        }
        catch
        {
            return (fallback, null, null);
        }
    }

    /// <summary>
    /// Returns a German message that tells the user what to do, or null if the API's own (English) text should be shown.
    /// </summary>
    /// <param name="problemType">The problem type returned by the API.</param>
    /// <param name="retryAfter">The wait time returned by the API, if any.</param>
    /// <returns>The message, or null for all other problem types.</returns>
    private static string? GetMessageForKnownProblem(string? problemType, TimeSpan? retryAfter) => problemType switch
    {
        HermesApiProblemTypeConstants.WRONG_CURRENT_PASSWORD =>
            "Das Passwort ist falsch.",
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
        HermesApiProblemTypeConstants.UNSUPPORTED_NEWS_FILTER =>
            "Diese Sprache oder dieses Land wird leider nicht unterstützt. Wähle bitte etwas anderes aus.",
        _ => null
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
}

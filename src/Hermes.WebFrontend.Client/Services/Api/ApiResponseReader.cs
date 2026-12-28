namespace Hermes.WebFrontend.Client.Services.Api;

/// <summary>
/// Explains in the language of the app why a request failed. The texts of the API are English and do not tell users what they can do.
/// </summary>
public static partial class ApiResponseReader
{
    /// <summary>
    /// Returns a message for the user and the type of the problem.
    /// </summary>
    /// <param name="response">The response of a failed request.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>A message for the user, and the type of the problem if the API returned one.</returns>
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
        HermesProblemTypeConstants.WRONG_CURRENT_PASSWORD =>
            Texts.ErrorWrongPassword,
        HermesProblemTypeConstants.EMAIL_ALREADY_EXISTS =>
            Texts.ErrorEmailAlreadyExists,
        HermesProblemTypeConstants.EMAIL_ALREADY_VERIFIED =>
            Texts.ErrorEmailAlreadyVerified,
        HermesProblemTypeConstants.EMAIL_NOT_VERIFIED =>
            Texts.ErrorEmailNotVerified,
        HermesProblemTypeConstants.SUBSCRIPTION_LIMIT_REACHED =>
            Texts.ErrorSubscriptionLimit,
        HermesProblemTypeConstants.VERIFICATION_MAIL_LIMIT_REACHED =>
            Texts.ErrorVerificationMailLimit.With(FormatWaitTime(retryAfter)),
        HermesProblemTypeConstants.NEWS_PREVIEW_LIMIT_REACHED =>
            Texts.ErrorNewsPreviewLimit.With(FormatWaitTime(retryAfter)),
        HermesProblemTypeConstants.NEWS_SEARCH_UNAVAILABLE =>
            Texts.ErrorNewsUnavailable,
        HermesProblemTypeConstants.NEWS_KEYWORD_REQUIRED =>
            Texts.ErrorNewsKeywordRequired,
        HermesProblemTypeConstants.PASSWORD_RESET_LINK_INVALID =>
            Texts.ErrorPasswordResetLink.With(UserLimitConstants.PASSWORD_RESET_LINK_VALIDITY_MINUTES),
        HermesProblemTypeConstants.UNSUPPORTED_NEWS_FILTER =>
            Texts.ErrorUnsupportedNewsFilter,
        HermesProblemTypeConstants.TWO_FACTOR_REQUIRED =>
            Texts.ErrorTwoFactorRequired,
        HermesProblemTypeConstants.INVALID_TWO_FACTOR_CODE =>
            Texts.ErrorTwoFactorCode,
        HermesProblemTypeConstants.TWO_FACTOR_LOCKED =>
            Texts.ErrorTwoFactorLocked.With(FormatWaitTime(retryAfter)),
        HermesProblemTypeConstants.AUTHENTICATOR_ALREADY_ENABLED =>
            Texts.ErrorAuthenticatorAlreadyEnabled,
        HermesProblemTypeConstants.AUTHENTICATOR_NOT_ENABLED =>
            Texts.ErrorAuthenticatorNotEnabled,
        _ => null
    };

    /// <summary>
    /// Names the inputs that the API rejected. Their names can also contain an index or a path, e.g. "Keywords[0]" or
    /// "$.sendAtTimes".
    /// </summary>
    private static string? GetMessage(Dictionary<string, JsonElement>? errors)
    {
        IEnumerable<string> labels = (errors?.Keys ?? Enumerable.Empty<string>())
            .Select(input => GetLabel(InputName().Match(input).Value))
            .OfType<string>()
            .Distinct();
        string text = string.Join(", ", labels);
        return text.Length > 0 ? Texts.ErrorCheckInputs.With(text) : null;
    }

    /// <summary>
    /// Returns how the app names an input of the API, or <see langword="null"/> if it does not show it.
    /// </summary>
    private static string? GetLabel(string input) => input.ToUpperInvariant() switch
    {
        "NAME" => Texts.Name,
        "EMAIL" => Texts.EmailAddress,
        "PASSWORD" => Texts.Password,
        "CURRENTPASSWORD" => Texts.CurrentPassword,
        "NEWPASSWORD" => Texts.NewPassword,
        "CODE" or "TWOFACTORCODE" => Texts.Code,
        "KEYWORDS" => Texts.Keywords,
        "CATEGORY" or "CATEGORIES" => Texts.Categories,
        "LANGUAGES" => Texts.Languages,
        "COUNTRIES" => Texts.Countries,
        "SENDONWEEKDAYS" => Texts.SendDays,
        "SENDATTIMES" => Texts.SendTimes,
        "TIMEZONE" => Texts.TimeZone,
        _ => null
    };

    private static string GetMessage(HttpStatusCode status, TimeSpan? retryAfter) => status switch
    {
        HttpStatusCode.BadRequest =>
            Texts.ErrorCheckInput,
        HttpStatusCode.Unauthorized =>
            Texts.ErrorUnauthorized,
        HttpStatusCode.NotFound =>
            Texts.ErrorNotFound,
        HttpStatusCode.TooManyRequests =>
            Texts.ErrorTooManyAttempts.With(FormatWaitTime(retryAfter)),
        HttpStatusCode.BadGateway or HttpStatusCode.ServiceUnavailable or HttpStatusCode.GatewayTimeout =>
            ConnectionProblem.Message,
        _ =>
            Texts.ErrorUnexpected.With((int)status)
    };

    /// <summary>
    /// Describes a wait time. Always rounds up, so a retry is never too early.
    /// </summary>
    /// <param name="waitTime">The wait time, if known.</param>
    /// <returns>For example "in 45 Sekunden" or "in etwa 3 Stunden".</returns>
    private static string FormatWaitTime(TimeSpan? waitTime) => waitTime switch
    {
        null => Texts.WaitALittle,
        { TotalSeconds: <= 1 } => Texts.WaitOneSecond,
        { TotalMinutes: < 2 } time => Texts.WaitSeconds.With(Math.Ceiling(time.TotalSeconds)),
        { TotalHours: <= 2 } time => Texts.WaitMinutes.With(Math.Ceiling(time.TotalMinutes)),
        { } time => Texts.WaitHours.With(Math.Ceiling(time.TotalHours))
    };

    [GeneratedRegex("[A-Za-z]+")]
    private static partial Regex InputName();

    /// <summary>An error as the API describes it (RFC 9457). The errors contain the names of the rejected inputs.</summary>
    private sealed record Problem(string? Type, Dictionary<string, JsonElement>? Errors);
}

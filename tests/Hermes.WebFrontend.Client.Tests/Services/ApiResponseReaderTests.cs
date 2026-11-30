using System.Net;
using System.Net.Http.Headers;
using System.Text;
using Hermes.WebFrontend.Client.ApiModels;
using Hermes.WebFrontend.Client.Services.Api;
using Xunit;

namespace Hermes.WebFrontend.Client.Tests.Services;

/// <summary>
/// Unit tests verifying which error message <see cref="ApiResponseReader"/> shows to the user.
/// </summary>
public sealed class ApiResponseReaderTests
{
    private static HttpResponseMessage CreateProblem(HttpStatusCode statusCode, string json) =>
        new(statusCode) { Content = new StringContent(json, Encoding.UTF8, "application/problem+json") };

    /// <summary>
    /// Tests that problems the user can solve are explained in German instead of showing the English API text.
    /// </summary>
    [Theory]
    [InlineData(HttpStatusCode.BadRequest, HermesApiProblemTypeConstants.WRONG_CURRENT_PASSWORD, "Das Passwort ist falsch.")]
    [InlineData(HttpStatusCode.Forbidden, HermesApiProblemTypeConstants.EMAIL_NOT_VERIFIED, "verifiziere zuerst deine E-Mail-Adresse")]
    [InlineData(HttpStatusCode.Conflict, HermesApiProblemTypeConstants.SUBSCRIPTION_LIMIT_REACHED, "maximale Anzahl an Abos")]
    [InlineData(HttpStatusCode.TooManyRequests, HermesApiProblemTypeConstants.NEWS_PREVIEW_LIMIT_REACHED, "Neue Suchen sind etwas später wieder möglich")]
    [InlineData(HttpStatusCode.ServiceUnavailable, HermesApiProblemTypeConstants.NEWS_SEARCH_UNAVAILABLE, "Live-Suche ist gerade nicht verfügbar")]
    [InlineData(HttpStatusCode.BadRequest, HermesApiProblemTypeConstants.NEWS_KEYWORD_REQUIRED, "Gib mindestens einen Suchbegriff ein")]
    [InlineData(HttpStatusCode.BadRequest, HermesApiProblemTypeConstants.UNSUPPORTED_NEWS_FILTER, "wird leider nicht unterstützt")]
    public async Task ReadErrorAsync_Should_ReturnGermanMessage_When_ProblemTypeIsKnown(
        HttpStatusCode statusCode, string problemType, string expectedText)
    {
        // Arrange
        using HttpResponseMessage response = CreateProblem(
            statusCode, $$"""{ "type": "{{problemType}}", "title": "Title", "detail": "English detail" }""");

        // Act
        (string message, string? type, _) = await ApiResponseReader.ReadErrorAsync(response);

        // Assert
        Assert.Contains(expectedText, message);
        Assert.DoesNotContain("English detail", message);
        Assert.Equal(problemType, type);
    }

    /// <summary>
    /// Tests that the wait time is shown in a readable unit and always rounded up (M22).
    /// </summary>
    [Theory]
    [InlineData(null, "etwas später")]
    [InlineData(1, "in 1 Sekunde")]
    [InlineData(45, "in 45 Sekunden")]
    [InlineData(119, "in 119 Sekunden")]
    [InlineData(120, "in etwa 2 Minuten")]
    [InlineData(121, "in etwa 3 Minuten")]
    [InlineData(7_200, "in etwa 120 Minuten")]
    [InlineData(7_201, "in etwa 3 Stunden")]
    [InlineData(86_400, "in etwa 24 Stunden")]
    public async Task ReadErrorAsync_Should_ShowWaitTime_When_TooManyVerificationMailsWereSent(int? retryAfterSeconds, string expectedWaitTime)
    {
        // Arrange
        using HttpResponseMessage response = CreateProblem(
            HttpStatusCode.TooManyRequests,
            $$"""{ "type": "{{HermesApiProblemTypeConstants.VERIFICATION_MAIL_LIMIT_REACHED}}", "detail": "English detail" }""");
        if (retryAfterSeconds is { } seconds)
            response.Headers.RetryAfter = new RetryConditionHeaderValue(TimeSpan.FromSeconds(seconds));

        // Act
        (string message, _, _) = await ApiResponseReader.ReadErrorAsync(response);

        // Assert
        Assert.Equal($"Vor Kurzem wurde schon ein Code verschickt. Ein neuer kann {expectedWaitTime} angefordert werden.", message);
    }

    /// <summary>
    /// Tests the message if the API is not available (F6). The website returns an empty 502 if it cannot reach the API, and
    /// a 504 if the API takes too long. The API returns 504 with an English text, and a proxy may return a web page.
    /// </summary>
    [Theory]
    [InlineData(HttpStatusCode.BadGateway, "")]
    [InlineData(HttpStatusCode.ServiceUnavailable, "<html>Error</html>")]
    [InlineData(HttpStatusCode.GatewayTimeout, "")]
    [InlineData(HttpStatusCode.GatewayTimeout, """{ "title": "Gateway Timeout", "detail": "The server took too long to respond." }""")]
    public async Task ReadErrorAsync_Should_ExplainThatHermesIsNotAvailable(HttpStatusCode statusCode, string body)
    {
        using HttpResponseMessage response = CreateProblem(statusCode, body);

        (string message, _, _) = await ApiResponseReader.ReadErrorAsync(response);

        Assert.Equal("Hermes ist gerade nicht erreichbar. Bitte versuche es in ein paar Minuten noch einmal.", message);
    }

    /// <summary>
    /// Tests the fallback order for all other problems: detail, then title, then the status code.
    /// </summary>
    [Theory]
    [InlineData("""{ "type": "https://example.org/other", "title": "Title", "detail": "Detail" }""", "Detail")]
    [InlineData("""{ "title": "Title" }""", "Title")]
    [InlineData("{}", "Anfrage fehlgeschlagen (400).")]
    [InlineData("no json", "Anfrage fehlgeschlagen (400).")]
    public async Task ReadErrorAsync_Should_FallBackToApiTextOrStatusCode_When_ProblemTypeIsUnknown(string json, string expectedMessage)
    {
        // Arrange
        using HttpResponseMessage response = CreateProblem(HttpStatusCode.BadRequest, json);

        // Act
        (string message, _, _) = await ApiResponseReader.ReadErrorAsync(response);

        // Assert
        Assert.Equal(expectedMessage, message);
    }
}

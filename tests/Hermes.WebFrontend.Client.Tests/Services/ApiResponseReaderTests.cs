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
    /// <summary>Everything that the app sends, except for IDs and switches, which are always valid.</summary>
    public static TheoryData<string> AllInputs =>
    [
        .. new[]
        {
            typeof(LoginRequestDto), typeof(RegisterRequestDto), typeof(UserProfileUpdateRequestDto), typeof(DeleteUserRequestDto),
            typeof(UserVerificationCodeRequestDto), typeof(NewsPreviewRequestDto), typeof(CreateNewsletterSubscriptionPayloadDto),
            typeof(UpdateNewsletterSubscriptionPayloadDto)
        }
            .SelectMany(request => request.GetProperties())
            .Select(property => property.Name)
            .Except(["Id", "UserId", "IsEnabled"])
    ];

    private static HttpResponseMessage CreateProblem(HttpStatusCode statusCode, string json) =>
        new(statusCode) { Content = new StringContent(json, Encoding.UTF8, "application/problem+json") };

    /// <summary>
    /// Tests that problems the user can solve are explained in German instead of showing the English API text.
    /// </summary>
    [Theory]
    [InlineData(HttpStatusCode.BadRequest, HermesApiProblemTypeConstants.WRONG_CURRENT_PASSWORD, "Das Passwort ist falsch.")]
    [InlineData(HttpStatusCode.Conflict, HermesApiProblemTypeConstants.EMAIL_ALREADY_EXISTS, "Diese E-Mail-Adresse wird schon verwendet.")]
    [InlineData(HttpStatusCode.Conflict, HermesApiProblemTypeConstants.EMAIL_ALREADY_VERIFIED, "ist schon verifiziert")]
    [InlineData(HttpStatusCode.Forbidden, HermesApiProblemTypeConstants.EMAIL_NOT_VERIFIED, "verifiziere zuerst deine E-Mail-Adresse")]
    [InlineData(HttpStatusCode.Conflict, HermesApiProblemTypeConstants.SUBSCRIPTION_LIMIT_REACHED, "maximale Anzahl an Abos")]
    [InlineData(HttpStatusCode.TooManyRequests, HermesApiProblemTypeConstants.NEWS_PREVIEW_LIMIT_REACHED, "Neue Suchen sind etwas später wieder möglich")]
    [InlineData(HttpStatusCode.ServiceUnavailable, HermesApiProblemTypeConstants.NEWS_SEARCH_UNAVAILABLE, "Live-Suche ist gerade nicht verfügbar")]
    [InlineData(HttpStatusCode.BadRequest, HermesApiProblemTypeConstants.NEWS_KEYWORD_REQUIRED, "Gib mindestens einen Suchbegriff ein")]
    [InlineData(HttpStatusCode.BadRequest, HermesApiProblemTypeConstants.UNSUPPORTED_NEWS_FILTER, "wird leider nicht unterstützt")]
    [InlineData(HttpStatusCode.BadRequest, HermesApiProblemTypeConstants.PASSWORD_RESET_LINK_INVALID, "Dieser Link funktioniert nicht mehr.")]
    public async Task ReadErrorAsync_Should_ReturnGermanMessage_When_ProblemTypeIsKnown(
        HttpStatusCode statusCode, string problemType, string expectedText)
    {
        // Arrange
        using HttpResponseMessage response = CreateProblem(
            statusCode, $$"""{ "type": "{{problemType}}", "title": "Title", "detail": "English detail" }""");

        // Act
        (string message, string? type) = await ApiResponseReader.ReadErrorAsync(response);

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
        (string message, _) = await ApiResponseReader.ReadErrorAsync(response);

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

        (string message, _) = await ApiResponseReader.ReadErrorAsync(response);

        Assert.Equal("Hermes ist gerade nicht erreichbar. Bitte versuche es in ein paar Minuten noch einmal.", message);
    }

    /// <summary>
    /// Tests that all other problems have a German message, too (F16). The app used to show the English text of the API.
    /// </summary>
    [Theory]
    [InlineData(HttpStatusCode.BadRequest, "Bitte prüfe deine Angaben.")]
    [InlineData(HttpStatusCode.Unauthorized, "Hermes konnte deine Anmeldung nicht prüfen. Versuche es noch einmal, oder melde dich neu an.")]
    [InlineData(HttpStatusCode.NotFound, "Das gibt es nicht mehr. Vielleicht hast du es in einem anderen Tab gelöscht.")]
    [InlineData(HttpStatusCode.TooManyRequests, "Das waren zu viele Versuche. Bitte versuche es in 42 Sekunden noch einmal.")]
    [InlineData(HttpStatusCode.InternalServerError, "Das hat leider nicht geklappt (Fehler 500). Bitte versuche es später noch einmal.")]
    public async Task ReadErrorAsync_Should_ReturnGermanMessage_When_ProblemTypeIsUnknown(HttpStatusCode statusCode, string expectedMessage)
    {
        // Arrange
        using HttpResponseMessage response = CreateProblem(
            statusCode, """{ "type": "https://example.org/other", "title": "Title", "detail": "English detail" }""");
        response.Headers.RetryAfter = new RetryConditionHeaderValue(TimeSpan.FromSeconds(42));

        // Act
        (string message, string? type) = await ApiResponseReader.ReadErrorAsync(response);

        // Assert
        Assert.Equal((expectedMessage, "https://example.org/other"), (message, type));
    }

    /// <summary>
    /// Tests that there is also a message if the API or a proxy returns something unexpected.
    /// </summary>
    [Theory]
    [InlineData("")]
    [InlineData("no json")]
    [InlineData("null")]
    [InlineData("[]")]
    [InlineData("""{ "type": 1, "errors": "none" }""")]
    public async Task ReadErrorAsync_Should_ReturnGermanMessage_When_AnswerIsUnexpected(string body)
    {
        using HttpResponseMessage response = CreateProblem(HttpStatusCode.BadRequest, body);

        (string message, string? type) = await ApiResponseReader.ReadErrorAsync(response);

        Assert.Equal(("Bitte prüfe deine Angaben.", null), (message, type));
    }

    /// <summary>
    /// Tests that the user learns which inputs the API rejected (F16). It also uses paths and indexes for their names.
    /// </summary>
    [Theory]
    [InlineData("""{ "Name": ["Too long"], "Email": ["Invalid", "Too long"] }""", "Bitte prüfe diese Angaben: Name, E-Mail-Adresse.")]
    [InlineData("""{ "Keywords[0]": ["Too long"], "Keywords[12]": ["Too long"], "$.sendAtTimes[1]": ["Invalid"] }""", "Bitte prüfe diese Angaben: Schlagworte, Sende-Zeiten.")]
    [InlineData("""{ "Name": ["Too long"], "request": ["Invalid"] }""", "Bitte prüfe diese Angaben: Name.")]
    [InlineData("""{ "request": ["The request field is required."] }""", "Bitte prüfe deine Angaben.")]
    [InlineData("{}", "Bitte prüfe deine Angaben.")]
    public async Task ReadErrorAsync_Should_NameInputs_When_ApiRejectsThem(string errors, string expectedMessage)
    {
        using HttpResponseMessage response = CreateProblem(
            HttpStatusCode.BadRequest, $$"""{ "title": "One or more validation errors occurred.", "errors": {{errors}} }""");

        (string message, _) = await ApiResponseReader.ReadErrorAsync(response);

        Assert.Equal(expectedMessage, message);
    }

    /// <summary>
    /// Tests that everything that users can enter has a German name, so this test also notices new inputs.
    /// </summary>
    [Theory]
    [MemberData(nameof(AllInputs))]
    public async Task ReadErrorAsync_Should_KnowAllInputs(string input)
    {
        using HttpResponseMessage response = CreateProblem(
            HttpStatusCode.BadRequest, $$"""{ "errors": { "{{input}}": ["Invalid"] } }""");

        (string message, _) = await ApiResponseReader.ReadErrorAsync(response);

        Assert.StartsWith("Bitte prüfe diese Angaben: ", message);
    }
}

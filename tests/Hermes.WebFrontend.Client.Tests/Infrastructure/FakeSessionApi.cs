using System.Globalization;
using System.Net;
using System.Text;
using System.Text.Json;
using Blazored.LocalStorage;
using Hermes.WebFrontend.Client.Services.Auth;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;

namespace Hermes.WebFrontend.Client.Tests.Infrastructure;

/// <summary>
/// Fake browser storage and refresh endpoint for testing the session handling. By default, the refresh endpoint returns new tokens.
/// </summary>
public sealed class FakeSessionApi : HttpMessageHandler
{
    private readonly Dictionary<string, string?> _storage = [];

    public FakeSessionApi(string? accessToken, string? refreshToken, DateTimeOffset? lastActivity = null)
    {
        _storage["hermes.auth.accessToken"] = accessToken;
        _storage["hermes.auth.refreshToken"] = refreshToken;
        _storage["hermes.auth.lastActivityUtc"] = lastActivity?.ToString("O", CultureInfo.InvariantCulture);

        Mock<ILocalStorageService> localStorage = new();
        localStorage.Setup(storage => storage.GetItemAsync<string>(It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .Returns<string, CancellationToken>((key, _) => ValueTask.FromResult(_storage.GetValueOrDefault(key)));
        localStorage.Setup(storage => storage.SetItemAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .Callback<string, string, CancellationToken>((key, value, _) => _storage[key] = value)
            .Returns(ValueTask.CompletedTask);
        localStorage.Setup(storage => storage.RemoveItemAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .Callback<string, CancellationToken>((key, _) => _storage.Remove(key))
            .Returns(ValueTask.CompletedTask);
        Tokens = new AuthTokenStore(localStorage.Object);

        Mock<IHttpClientFactory> httpFactory = new();
        httpFactory.Setup(factory => factory.CreateClient(AuthSessionService.ANONYMOUS_HTTP_CLIENT_NAME))
            .Returns(() => new HttpClient(this, disposeHandler: false) { BaseAddress = new Uri("http://localhost:5165/") });
        Session = new AuthSessionService(Tokens, httpFactory.Object, Config.Object, NullLogger<AuthSessionService>.Instance);
        Respond = _ => Task.FromResult(NewTokens());
    }

    public AuthTokenStore Tokens { get; }

    public AuthSessionService Session { get; }

    public Mock<IConfiguration> Config { get; } = new();

    /// <summary>The refresh tokens sent to the API, in order.</summary>
    public List<string> SentRefreshTokens { get; } = [];

    /// <summary>How the refresh endpoint answers.</summary>
    public Func<CancellationToken, Task<HttpResponseMessage>> Respond { get; set; }

    /// <summary>The refresh token in the browser storage.</summary>
    public string? StoredRefreshToken => _storage.GetValueOrDefault("hermes.auth.refreshToken");

    /// <summary>Creates the successful response with new tokens.</summary>
    public static HttpResponseMessage NewTokens() => Json(
        HttpStatusCode.OK,
        $$"""{ "accessToken": "{{TestJwt.ExpiringIn(TimeSpan.FromMinutes(15))}}", "refreshToken": "refresh-2" }""");

    public static HttpResponseMessage Json(HttpStatusCode statusCode, string json) =>
        new(statusCode) { Content = new StringContent(json, Encoding.UTF8, "application/json") };

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        using JsonDocument body = JsonDocument.Parse(await request.Content!.ReadAsStringAsync(CancellationToken.None));
        SentRefreshTokens.Add(body.RootElement.GetProperty("refreshToken").GetString()!);
        return await Respond(cancellationToken);
    }
}

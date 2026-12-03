using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Hermes.WebFrontend.Client.Services.Auth;
using Hermes.WebFrontend.Client.Tests.Infrastructure;
using Hermes.WebFrontend.Middleware;
using Hermes.WebFrontend.Session;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Microsoft.Net.Http.Headers;
using Xunit;
using SameSiteMode = Microsoft.Net.Http.Headers.SameSiteMode;

namespace Hermes.WebFrontend.Client.Tests.WebHost;

/// <summary>
/// Tests that the website keeps the tokens in cookies that no script can read (F5), adds the access token to API requests,
/// renews it (F4, F7), and ends sessions. A small real API shows what arrives there.
/// </summary>
public sealed class SessionTests(WebApplicationFactory<SecurityHeadersMiddleware> factory)
    : IClassFixture<WebApplicationFactory<SecurityHeadersMiddleware>>, IAsyncLifetime
{
    private const string LOGIN = "auth/login";
    private const string REFRESH = "auth/refresh";
    private const string LOGOUT = "auth/logout";
    private const string PROFILE = "users/42";
    private const string USER = """{"userId":42,"name":"Erika"}""";

    // Real refresh tokens also contain these characters, which have to be encoded in cookies.
    private const string REFRESH_TOKEN = "old+/token==";
    private const string NEW_REFRESH_TOKEN = "new+/token==";

    private static readonly string _validToken = TestJwt.Create(TimeSpan.FromMinutes(10));
    private static readonly string _expiredToken = TestJwt.Create(TimeSpan.FromMinutes(-10));
    private static readonly string _newToken = TestJwt.Create(TimeSpan.FromMinutes(15));
    private static readonly object _credentials = new { email = "erika@example.com", password = "Änderung" };

    /// <summary>Successful responses that do not contain valid tokens, or no response at all.</summary>
    private static readonly string[] _invalidResponses =
        ["offline", "html", "empty", "null", "no access token", "no user", "no refresh token", "expired refresh token", "no expiry"];

    private FakeApi _api = null!;
    private WebApplicationFactory<SecurityHeadersMiddleware> _website = null!;
    private HttpClient _browser = null!;

    public static TheoryData<string> InvalidResponses => [.. _invalidResponses];

    /// <summary>
    /// Problems while renewing the tokens that do not mean that the session has ended. For example, 429 can be caused by
    /// other users in the same network.
    /// </summary>
    public static TheoryData<string> Problems => [.. _invalidResponses, "404", "429", "500", "503"];

    /// <summary>Access tokens that have to be renewed before the API gets them.</summary>
    public static TheoryData<string?> TokensToRenew => [TestJwt.Create(TimeSpan.FromSeconds(20)), _expiredToken, "invalid", null];

    /// <summary>Access and refresh tokens that do not show who is signed in.</summary>
    public static TheoryData<string?, string?> UnusableTokens => new()
    {
        { null, null },
        { null, REFRESH_TOKEN },
        { _validToken, null },
        { _validToken, "" },
        { "", REFRESH_TOKEN },
        { "invalid", REFRESH_TOKEN },
        { "not.base64!.token", REFRESH_TOKEN },
        { "no.anNvbg.token", REFRESH_TOKEN },
        { "header.bnVsbA.null", REFRESH_TOKEN },
        { TestJwt.Create(TimeSpan.FromMinutes(10), userId: null), REFRESH_TOKEN },
        { TestJwt.Create(TimeSpan.FromMinutes(10), userId: "Erika"), REFRESH_TOKEN },
    };

    public async Task InitializeAsync()
    {
        _api = await FakeApi.StartAsync();
        _api.RespondWith(LOGIN, CreateTokens());
        _api.RespondWith(REFRESH, CreateTokens());
        _website = factory.CreateWebsite(_api.Address);
        _browser = _website.CreateBrowser();
    }

    public async Task DisposeAsync()
    {
        _browser.Dispose();
        await _website.DisposeAsync();
        await _api.DisposeAsync();
    }

    /// <summary>
    /// Tests that the tokens are only in cookies that scripts cannot read. With HTTPS, the cookies are always sent encrypted,
    /// and neither subdomains nor scripts can set them, which requires the path "/" and no domain. The API limits sign-ins per
    /// address, so it must get the address of the visitor.
    /// </summary>
    [Theory]
    [InlineData("https", "__Host-Http-", true)]
    [InlineData("http", "", false)]
    public async Task Signing_in_stores_the_tokens_only_in_protected_cookies(string scheme, string expectedPrefix, bool expectsSecure)
    {
        // Arrange
        using HttpClient browser = _website.CreateBrowser($"{scheme}://localhost");

        // Act
        using HttpResponseMessage response = await SendAsync(HttpMethod.Post, "/session", null, null, _credentials, browser: browser);

        // Assert
        Assert.Equal((HttpStatusCode.OK, USER), (response.StatusCode, await response.Content.ReadAsStringAsync()));
        Assert.Equal(
            [($"{expectedPrefix}hermes-access", _newToken), ($"{expectedPrefix}hermes-refresh", NEW_REFRESH_TOKEN)],
            GetCookies(response).Select(GetNameAndValue));
        Assert.All(GetCookies(response), cookie =>
        {
            Assert.True(cookie.HttpOnly);
            Assert.Equal((SameSiteMode.Strict, "/", false), (cookie.SameSite, cookie.Path.ToString(), cookie.Domain.HasValue));
            Assert.Equal((expectsSecure, TimeSpan.FromDays(7)), (cookie.Secure, cookie.MaxAge));
        });

        FakeApi.ApiRequest request = Assert.Single(_api.Requests);
        Assert.Equal((LOGIN, "erika@example.com", "Änderung"), (request.Path, GetValue(request, "email"), GetValue(request, "password")));
        Assert.Equal(
            (TestWebsite.Visitor.ToString(), scheme), (request.GetHeader("X-Forwarded-For"), request.GetHeader("X-Forwarded-Proto")));
    }

    /// <summary>
    /// Tests that the code of two-factor sign-in reaches the API together with the address and the password. Without it,
    /// users with two-factor sign-in could never sign in through the website.
    /// </summary>
    [Fact]
    public async Task Signing_in_forwards_the_two_factor_code()
    {
        // Act
        using HttpResponseMessage response = await SendAsync(
            HttpMethod.Post, "/session", null, null, new { email = "erika@example.com", password = "Änderung", twoFactorCode = "123 456" });

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        FakeApi.ApiRequest request = Assert.Single(_api.Requests);
        Assert.Equal(("erika@example.com", "Änderung", "123 456"), (GetValue(request, "email"), GetValue(request, "password"), GetValue(request, "twoFactorCode")));
    }

    /// <summary>
    /// Tests that the cookies expire with the refresh token, or earlier after the configured time without any activity.
    /// </summary>
    [Theory]
    [InlineData("7", 1, 1)]
    [InlineData("7", 30, 7)]
    [InlineData("2", 30, 2)]
    public async Task Cookies_expire_in_time(string idleTimeoutDays, int refreshTokenDays, int expectedDays)
    {
        // Arrange
        _api.RespondWith(LOGIN, CreateTokens(refreshTokenLifetime: TimeSpan.FromDays(refreshTokenDays)));
        using WebApplicationFactory<SecurityHeadersMiddleware> website =
            factory.CreateWebsite(_api.Address, ("Session:IdleTimeoutDays", idleTimeoutDays));
        using HttpClient browser = website.CreateBrowser();

        // Act
        using HttpResponseMessage response = await SendAsync(HttpMethod.Post, "/session", null, null, _credentials, browser: browser);

        // Assert
        Assert.Equal(2, GetCookies(response).Length);
        Assert.All(GetCookies(response), cookie => Assert.InRange(cookie.MaxAge!.Value.TotalDays, expectedDays - 0.01, expectedDays));
    }

    /// <summary>
    /// Tests that the app learns why signing in was not possible, e.g. because of a wrong password, and how long to wait.
    /// </summary>
    [Theory]
    [InlineData(HttpStatusCode.Unauthorized, null)]
    [InlineData(HttpStatusCode.TooManyRequests, "17")]
    public async Task Rejected_sign_ins_stay_unchanged(HttpStatusCode status, string? retryAfter)
    {
        // Arrange
        const string PROBLEM = """{"detail":"Ungültig"}""";
        _api.Responses[LOGIN] = context =>
        {
            context.Response.Headers.RetryAfter = retryAfter;
            return Task.FromResult(Results.Text(PROBLEM, "application/problem+json", Encoding.UTF8, (int)status));
        };

        // Act
        using HttpResponseMessage response = await SendAsync(HttpMethod.Post, "/session", null, null, _credentials);

        // Assert
        Assert.Equal((status, PROBLEM), (response.StatusCode, await response.Content.ReadAsStringAsync()));
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        Assert.Equal(retryAfter, response.Headers.RetryAfter?.ToString());
        Assert.Empty(GetCookies(response));
    }

    /// <summary>
    /// Tests that the app never gets a successful response of the API, because it could contain tokens.
    /// </summary>
    [Theory]
    [MemberData(nameof(InvalidResponses))]
    public async Task Invalid_responses_to_signing_in_return_502(string problem)
    {
        CauseProblem(LOGIN, problem);

        using HttpResponseMessage response = await SendAsync(HttpMethod.Post, "/session", null, null, _credentials);

        Assert.Equal((HttpStatusCode.BadGateway, ""), (response.StatusCode, await response.Content.ReadAsStringAsync()));
        Assert.Empty(GetCookies(response));
    }

    /// <summary>
    /// Tests that the app always learns who is signed in, even if the access token has expired and the API is not available.
    /// </summary>
    [Fact]
    public async Task User_is_known_without_the_api()
    {
        using HttpResponseMessage response = await SendAsync(HttpMethod.Get, "/session", _expiredToken);

        Assert.Equal((HttpStatusCode.OK, USER), (response.StatusCode, await response.Content.ReadAsStringAsync()));
        Assert.Empty(_api.Requests);
    }

    /// <summary>
    /// Tests that nobody counts as signed in with missing or invalid cookies.
    /// </summary>
    [Theory]
    [MemberData(nameof(UnusableTokens))]
    public async Task Nobody_is_signed_in_without_valid_cookies(string? accessToken, string? refreshToken)
    {
        using HttpResponseMessage response = await SendAsync(HttpMethod.Get, "/session", accessToken, refreshToken);

        Assert.Equal((HttpStatusCode.NoContent, ""), (response.StatusCode, await response.Content.ReadAsStringAsync()));
    }

    /// <summary>
    /// Tests that the website only accepts cookies with the prefix if it uses HTTPS. Subdomains could set the others, e.g. to
    /// sign in a visitor with another account.
    /// </summary>
    [Fact]
    public async Task Cookies_without_the_prefix_are_ignored_with_https()
    {
        using HttpRequestMessage request = new(HttpMethod.Get, "/session");
        request.Headers.Add(AppHeader.NAME, AppHeader.VALUE);
        request.Headers.Add("Cookie", $"hermes-access={_validToken}; hermes-refresh=token");

        using HttpResponseMessage response = await _browser.SendAsync(request);

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
    }

    /// <summary>
    /// Tests that the API gets the access token of the visitor, but not the cookies. The response must never be stored by
    /// caches, because it contains user data (see <see cref="SendAsync"/>), even if the API allows it.
    /// </summary>
    [Fact]
    public async Task Api_requests_of_the_app_get_the_access_token()
    {
        // Arrange
        string accessToken = TestJwt.Create(TimeSpan.FromSeconds(60));
        _api.Responses[PROFILE] = context =>
        {
            context.Response.Headers.CacheControl = "public, max-age=60";
            return Task.FromResult(Results.Ok());
        };

        // Act
        using HttpResponseMessage response = await SendAsync(HttpMethod.Get, "/api/v1/users/42", accessToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        FakeApi.ApiRequest request = Assert.Single(_api.Requests);
        Assert.Equal(($"Bearer {accessToken}", null), (request.GetHeader("Authorization"), request.GetHeader("Cookie")));
        Assert.Empty(GetCookies(response));
    }

    /// <summary>
    /// Tests that other websites cannot use the session of a visitor, because they cannot send the header of the app.
    /// </summary>
    [Theory]
    [InlineData(null)]
    [InlineData("0")]
    public async Task Other_api_requests_do_not_get_the_access_token(string? appHeader)
    {
        using HttpResponseMessage response = await SendAsync(HttpMethod.Get, "/api/v1/users/42", _expiredToken, appHeader: appHeader);

        FakeApi.ApiRequest request = Assert.Single(_api.Requests);
        Assert.Equal((PROFILE, null, null), (request.Path, request.GetHeader("Authorization"), request.GetHeader("Cookie")));
        Assert.Empty(GetCookies(response));
    }

    /// <summary>
    /// Tests that the access token is renewed shortly before it expires, so it cannot expire on its way to the API. The API
    /// limits renewals per address, so it must get the address of the visitor.
    /// </summary>
    [Theory]
    [MemberData(nameof(TokensToRenew))]
    public async Task Access_token_is_renewed_before_it_expires(string? accessToken)
    {
        using HttpResponseMessage response = await SendAsync(HttpMethod.Get, "/api/v1/users/42", accessToken);

        FakeApi.ApiRequest[] requests = [.. _api.Requests];
        Assert.Equal([REFRESH, PROFILE], requests.Select(request => request.Path));
        Assert.Equal(REFRESH_TOKEN, GetValue(requests[0], "refreshToken"));
        Assert.Equal(
            (TestWebsite.Visitor.ToString(), "https"), (requests[0].GetHeader("X-Forwarded-For"), requests[0].GetHeader("X-Forwarded-Proto")));
        Assert.Equal($"Bearer {_newToken}", requests[1].GetHeader("Authorization"));
        AssertNewCookies(response);
    }

    /// <summary>
    /// Tests that requests at the same time share one renewal, because the API limits renewals per address. Each call of
    /// the service returns once it waits for the renewal. So all of them are waiting before the API completes it.
    /// </summary>
    [Fact(Timeout = 30_000)]
    public async Task Parallel_requests_share_one_renewal()
    {
        // Arrange
        TaskCompletionSource finishRenewal = HoldBackRenewal();
        SessionService sessions = _website.Services.GetRequiredService<SessionService>();
        HttpContext[] requests = [.. Enumerable.Range(0, 5).Select(_ => CreateRequest())];

        // Act
        Task<(SessionStatus, string?)>[] results = await Task.WhenAll(requests.Select(request =>
            Task.Factory.StartNew(() => sessions.GetAccessTokenAsync(request), TaskCreationOptions.LongRunning)));
        finishRenewal.SetResult();

        // Assert
        Assert.All(await Task.WhenAll(results), result => Assert.Equal((SessionStatus.SignedIn, _newToken), result));
        Assert.All(requests, request =>
            AssertNewCookies(SetCookieHeaderValue.ParseList([.. request.Response.Headers.SetCookie.OfType<string>()])));
        Assert.Equal([REFRESH], _api.Requests.Select(request => request.Path));
    }

    /// <summary>
    /// Tests that a renewal is completed even if the visitor cancels the request that started it, e.g. by leaving the page.
    /// Other requests may wait for the same renewal.
    /// </summary>
    [Fact(Timeout = 30_000)]
    public async Task Canceled_request_does_not_cancel_the_renewal()
    {
        // Arrange: both calls return once they wait for the renewal
        TaskCompletionSource finishRenewal = HoldBackRenewal();
        SessionService sessions = _website.Services.GetRequiredService<SessionService>();
        using CancellationTokenSource leavePage = new();
        Task<(SessionStatus, string?)> canceled = sessions.GetAccessTokenAsync(CreateRequest(leavePage.Token));
        Task<(SessionStatus, string?)> waiting = sessions.GetAccessTokenAsync(CreateRequest());

        // Act
        await leavePage.CancelAsync();
        finishRenewal.SetResult();

        // Assert
        Assert.Equal((SessionStatus.SignedIn, _newToken), await waiting);
        Assert.Equal((SessionStatus.SignedIn, _newToken), await canceled);
        Assert.Equal([REFRESH], _api.Requests.Select(request => request.Path));
    }

    /// <summary>
    /// Tests that visitors stay signed in if their tokens cannot be renewed for now (F22), and the next request tries again.
    /// Without a token, the API would respond with 401, and the app would end the session. So nothing is forwarded.
    /// </summary>
    [Theory]
    [MemberData(nameof(Problems))]
    public async Task Session_continues_after_problems_with_the_api(string problem)
    {
        // Act & Assert: problem
        CauseProblem(REFRESH, problem);
        using HttpResponseMessage failed = await SendAsync(HttpMethod.Get, "/api/v1/users/42", _expiredToken);
        Assert.Equal((HttpStatusCode.ServiceUnavailable, ""), (failed.StatusCode, await failed.Content.ReadAsStringAsync()));
        Assert.Empty(GetCookies(failed));

        // Act & Assert: the API works again
        _api.RespondWith(REFRESH, CreateTokens());
        using HttpResponseMessage successful = await SendAsync(HttpMethod.Get, "/api/v1/users/42", _expiredToken);
        AssertNewCookies(successful);
        Assert.Equal([REFRESH, REFRESH, PROFILE], _api.Requests.Select(request => request.Path));
    }

    /// <summary>
    /// Tests that the session ends if the API rejects the refresh token, e.g. after signing out on all devices. Requests
    /// that work without signing in must still be possible.
    /// </summary>
    [Fact]
    public async Task Session_ends_if_the_api_rejects_the_refresh_token()
    {
        _api.RespondWith(REFRESH, Results.Unauthorized());

        using HttpResponseMessage response = await SendAsync(HttpMethod.Get, "/api/v1/users/42", _expiredToken);

        AssertDeletedCookies(response);
        Assert.Equal([(REFRESH, null), (PROFILE, null)], _api.Requests.Select(request => (request.Path, request.GetHeader("Authorization"))));
    }

    /// <summary>
    /// Tests that the new tokens are not lost if the API fails right after it has renewed them. It only accepts the old
    /// refresh token for a short time and would end the session afterwards.
    /// </summary>
    [Fact]
    public async Task New_tokens_are_kept_if_the_api_fails_afterwards()
    {
        _api.Fail(PROFILE);

        using HttpResponseMessage response = await SendAsync(HttpMethod.Get, "/api/v1/users/42", _expiredToken);

        Assert.Equal(HttpStatusCode.BadGateway, response.StatusCode);
        AssertNewCookies(response);
    }

    /// <summary>
    /// Tests that the app can replace an access token that has not expired. The API may reject it earlier, e.g. because it
    /// has a new signing key (F7).
    /// </summary>
    [Fact]
    public async Task App_can_renew_a_token_that_has_not_expired()
    {
        using HttpResponseMessage response = await SendAsync(HttpMethod.Post, "/session/renew", _validToken);

        Assert.Equal((HttpStatusCode.OK, USER), (response.StatusCode, await response.Content.ReadAsStringAsync()));
        AssertNewCookies(response);
    }

    /// <summary>
    /// Tests that the app learns whether the session has ended, or whether this is not clear for now.
    /// </summary>
    [Fact]
    public async Task App_learns_why_a_token_cannot_be_renewed()
    {
        // Act & Assert: not signed in
        using HttpResponseMessage anonymous = await SendAsync(HttpMethod.Post, "/session/renew", _validToken, refreshToken: null);
        Assert.Equal((HttpStatusCode.NoContent, 0), (anonymous.StatusCode, _api.Requests.Count));

        // Act & Assert: the API does not work
        _api.Fail(REFRESH);
        using HttpResponseMessage unavailable = await SendAsync(HttpMethod.Post, "/session/renew", _validToken);
        Assert.Equal((HttpStatusCode.ServiceUnavailable, 0), (unavailable.StatusCode, GetCookies(unavailable).Length));

        // Act & Assert: the API rejects the refresh token
        _api.RespondWith(REFRESH, Results.Unauthorized());
        using HttpResponseMessage ended = await SendAsync(HttpMethod.Post, "/session/renew", _validToken);
        Assert.Equal(HttpStatusCode.NoContent, ended.StatusCode);
        AssertDeletedCookies(ended);
    }

    /// <summary>
    /// Tests that signing out only ends this session (H8), because the API gets the refresh token. If the access token has
    /// expired, it is renewed first.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Signing_out_only_ends_this_session(bool isExpired)
    {
        using HttpResponseMessage response = await SendAsync(HttpMethod.Delete, "/session", isExpired ? _expiredToken : _validToken);

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        AssertDeletedCookies(response);
        Assert.Equal(isExpired ? [REFRESH, LOGOUT] : [LOGOUT], _api.Requests.Select(request => request.Path));
        AssertLogout(_api.Requests.Last(), REFRESH_TOKEN, isExpired ? _newToken : _validToken);
    }

    /// <summary>
    /// Tests that signing out never ends all sessions by accident. This would happen without a refresh token.
    /// </summary>
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData(" ")]
    public async Task Signing_out_without_a_refresh_token_only_deletes_the_cookies(string? refreshToken)
    {
        using HttpResponseMessage response = await SendAsync(HttpMethod.Delete, "/session", _validToken, refreshToken);

        Assert.Equal((HttpStatusCode.NoContent, 0), (response.StatusCode, _api.Requests.Count));
        AssertDeletedCookies(response);
    }

    /// <summary>
    /// Tests that visitors can always sign out on this device, even if the API does not work.
    /// </summary>
    [Theory]
    [InlineData(LOGOUT, "offline")]
    [InlineData(LOGOUT, "401")]
    [InlineData(LOGOUT, "500")]
    [InlineData(REFRESH, "offline")]
    [InlineData(REFRESH, "401")]
    public async Task Signing_out_also_works_without_the_api(string path, string problem)
    {
        CauseProblem(path, problem);

        using HttpResponseMessage response = await SendAsync(HttpMethod.Delete, "/session", _expiredToken);

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        AssertDeletedCookies(response);
    }

    /// <summary>
    /// Tests that signing out everywhere sends no refresh token, so the API ends all sessions.
    /// </summary>
    [Fact]
    public async Task Signing_out_everywhere_ends_all_sessions()
    {
        using HttpResponseMessage response = await SendAsync(HttpMethod.Delete, "/session/all", _validToken);

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        AssertDeletedCookies(response);
        AssertLogout(Assert.Single(_api.Requests), null, _validToken);
    }

    /// <summary>
    /// Tests that visitors stay signed in if not all sessions could be ended. Otherwise, they would wrongly assume it worked.
    /// The tokens may have been renewed before, so the new ones must not be lost.
    /// </summary>
    [Theory]
    [InlineData(LOGOUT, "offline", true)]
    [InlineData(LOGOUT, "500", true)]
    [InlineData(REFRESH, "offline", false)]
    public async Task Signing_out_everywhere_can_be_tried_again(string path, string problem, bool isRenewed)
    {
        CauseProblem(path, problem);

        using HttpResponseMessage response = await SendAsync(HttpMethod.Delete, "/session/all", _expiredToken);

        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        if (isRenewed)
            AssertNewCookies(response);
        else
            Assert.Empty(GetCookies(response));
    }

    /// <summary>
    /// Tests that signing out everywhere is also successful if this session has already ended.
    /// </summary>
    [Fact]
    public async Task Signing_out_everywhere_works_if_the_session_has_ended()
    {
        _api.RespondWith(REFRESH, Results.Unauthorized());

        using HttpResponseMessage response = await SendAsync(HttpMethod.Delete, "/session/all", _expiredToken);

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        AssertDeletedCookies(response);
    }

    /// <summary>
    /// Tests that other websites can neither sign visitors in or out nor use their session in any other way.
    /// </summary>
    [Theory]
    [InlineData("GET", "/session")]
    [InlineData("POST", "/session")]
    [InlineData("POST", "/session/renew")]
    [InlineData("DELETE", "/session")]
    [InlineData("DELETE", "/session/all")]
    public async Task Endpoints_need_the_header_of_the_app(string method, string path)
    {
        using HttpResponseMessage response = await SendAsync(
            HttpMethod.Parse(method), path, _validToken, body: method == "POST" ? _credentials : null, appHeader: null);

        Assert.Equal((HttpStatusCode.BadRequest, ""), (response.StatusCode, await response.Content.ReadAsStringAsync()));
        Assert.Empty(GetCookies(response));
        Assert.Empty(_api.Requests);
    }

    /// <summary>
    /// Tests that the website does not start with an unusable time.
    /// </summary>
    [Theory]
    [InlineData("0")]
    [InlineData("366")]
    public void Website_does_not_start_with_an_invalid_idle_timeout(string days)
    {
        using WebApplicationFactory<SecurityHeadersMiddleware> website =
            factory.CreateWebsite(_api.Address, ("Session:IdleTimeoutDays", days));

        OptionsValidationException exception = Assert.Throws<OptionsValidationException>(() => website.CreateClient());

        Assert.Contains("IdleTimeoutDays", exception.Message);
    }

    private static IResult CreateTokens(
        string? accessToken = null, string refreshToken = NEW_REFRESH_TOKEN, TimeSpan? refreshTokenLifetime = null) =>
        Results.Json(new
        {
            success = true,
            accessToken = accessToken ?? _newToken,
            refreshToken,
            refreshTokenExpiresAt = DateTimeOffset.UtcNow + (refreshTokenLifetime ?? TimeSpan.FromDays(30)),
        });

    private void CauseProblem(string path, string problem)
    {
        if (problem == "offline")
        {
            _api.Fail(path);
            return;
        }

        _api.RespondWith(path, problem switch
        {
            "html" => Results.Text("<html>Please sign in to the Wi-Fi</html>", "text/html"),
            "empty" => Results.Ok(),
            "null" => Results.Text("null", "application/json"),
            "no access token" => CreateTokens(accessToken: ""),
            "no user" => CreateTokens(accessToken: TestJwt.Create(TimeSpan.FromMinutes(15), userId: null)),
            "no refresh token" => CreateTokens(refreshToken: ""),
            "expired refresh token" => CreateTokens(refreshTokenLifetime: TimeSpan.FromMinutes(-1)),
            "no expiry" => Results.Json(new { accessToken = _newToken, refreshToken = NEW_REFRESH_TOKEN }),
            _ => Results.StatusCode(int.Parse(problem)),
        });
    }

    /// <summary>
    /// Sends a request like a browser and checks that no cache stores the response if it may contain user data or cookies.
    /// </summary>
    private async Task<HttpResponseMessage> SendAsync(
        HttpMethod method,
        string path,
        string? accessToken,
        string? refreshToken = REFRESH_TOKEN,
        object? body = null,
        string? appHeader = AppHeader.VALUE,
        HttpClient? browser = null,
        CancellationToken cancellationToken = default)
    {
        using HttpRequestMessage request = new(method, path) { Content = body is null ? null : JsonContent.Create(body) };
        if (appHeader is not null)
            request.Headers.Add(AppHeader.NAME, appHeader);
        if (accessToken is not null)
            request.Headers.Add("Cookie", $"__Host-Http-hermes-access={Uri.EscapeDataString(accessToken)}");
        if (refreshToken is not null)
            request.Headers.Add("Cookie", $"__Host-Http-hermes-refresh={Uri.EscapeDataString(refreshToken)}");

        HttpResponseMessage response = await (browser ?? _browser).SendAsync(request, cancellationToken);
        if (appHeader == AppHeader.VALUE || path.StartsWith("/session", StringComparison.Ordinal))
            Assert.True(response.Headers.CacheControl?.NoStore);
        return response;
    }

    /// <summary>
    /// Creates a request for calling the service directly. Its access token has expired.
    /// </summary>
    private static DefaultHttpContext CreateRequest(CancellationToken cancellationToken = default)
    {
        DefaultHttpContext context = new() { RequestAborted = cancellationToken };
        context.Request.Scheme = "https";
        context.Request.Headers.Cookie =
            $"__Host-Http-hermes-access={_expiredToken}; __Host-Http-hermes-refresh={Uri.EscapeDataString(REFRESH_TOKEN)}";
        return context;
    }

    /// <summary>
    /// Makes the API wait before it returns new tokens.
    /// </summary>
    /// <returns>Set its result to complete the renewal.</returns>
    private TaskCompletionSource HoldBackRenewal()
    {
        TaskCompletionSource finishRenewal = new(TaskCreationOptions.RunContinuationsAsynchronously);
        _api.Responses[REFRESH] = async _ =>
        {
            await finishRenewal.Task;
            return CreateTokens();
        };
        return finishRenewal;
    }

    private static string? GetValue(FakeApi.ApiRequest request, string name)
    {
        using JsonDocument body = JsonDocument.Parse(request.Body);
        return body.RootElement.GetProperty(name).GetString();
    }

    private static SetCookieHeaderValue[] GetCookies(HttpResponseMessage response) =>
        response.Headers.TryGetValues("Set-Cookie", out IEnumerable<string>? values)
            ? [.. SetCookieHeaderValue.ParseList([.. values])]
            : [];

    private static (string Name, string Value) GetNameAndValue(SetCookieHeaderValue cookie) =>
        (cookie.Name.ToString(), Uri.UnescapeDataString(cookie.Value.ToString()));

    private static void AssertNewCookies(HttpResponseMessage response) => AssertNewCookies(GetCookies(response));

    private static void AssertNewCookies(IEnumerable<SetCookieHeaderValue> cookies) => Assert.Equal(
        [("__Host-Http-hermes-access", _newToken), ("__Host-Http-hermes-refresh", NEW_REFRESH_TOKEN)],
        cookies.Select(GetNameAndValue));

    /// <summary>Browsers only delete cookies with this prefix if the response repeats what the prefix requires.</summary>
    private static void AssertDeletedCookies(HttpResponseMessage response)
    {
        Assert.Equal(
            [("__Host-Http-hermes-access", ""), ("__Host-Http-hermes-refresh", "")], GetCookies(response).Select(GetNameAndValue));
        Assert.All(GetCookies(response), cookie =>
            Assert.Equal((DateTimeOffset.UnixEpoch, true, "/"), (cookie.Expires, cookie.Secure, cookie.Path.ToString())));
    }

    private static void AssertLogout(FakeApi.ApiRequest request, string? refreshToken, string accessToken)
    {
        Assert.Equal((LOGOUT, refreshToken), (request.Path, GetValue(request, "refreshToken")));
        Assert.Equal($"Bearer {accessToken}", request.GetHeader("Authorization"));
    }
}

using System.Net;
using Blazored.LocalStorage;
using Hermes.WebFrontend.Client.Services.Auth;
using Hermes.WebFrontend.Client.Services.NewsService;
using Hermes.WebFrontend.Client.Tests.Infrastructure;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.JSInterop;
using Moq;
using Xunit;

namespace Hermes.WebFrontend.Client.Tests.Services;

/// <summary>
/// Unit tests verifying which sessions <see cref="AuthLogoutService"/> ends and when the user is signed out locally.
/// </summary>
public sealed class AuthLogoutServiceTests
{
    private const string LOGOUT_URL = "http://localhost:5165/api/v1/auth/logout";
    private const string SIGN_OUT_FUNCTION = "hermesAuth.signOutAndReload";

    private readonly Mock<ILocalStorageService> _localStorage = new();
    private readonly Mock<IJSRuntime> _js = new();
    private readonly TestNavigationManager _navigation = new();
    private readonly FakeApi _api = new();

    /// <summary>Records each request with its body and returns the configured response.</summary>
    private sealed class FakeApi : HttpMessageHandler
    {
        public List<string> Requests { get; } = [];

        public HttpStatusCode StatusCode { get; set; } = HttpStatusCode.NoContent;

        public bool IsOffline { get; set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Requests.Add($"{request.Method} {request.RequestUri} {await request.Content!.ReadAsStringAsync(cancellationToken)}");
            return IsOffline ? throw new HttpRequestException("offline") : new HttpResponseMessage(StatusCode);
        }
    }

    private (AuthLogoutService Sut, AuthTokenStore Tokens) CreateSut(string? storedRefreshToken = "refresh-1")
    {
        _localStorage.Setup(storage => storage.GetItemAsync<string>("hermes.auth.accessToken", It.IsAny<CancellationToken>()))
            .ReturnsAsync("access-1");
        _localStorage.Setup(storage => storage.GetItemAsync<string>("hermes.auth.refreshToken", It.IsAny<CancellationToken>()))
            .ReturnsAsync(storedRefreshToken);

        AuthTokenStore tokens = new(_localStorage.Object);
        AuthLogoutService sut = new(
            new HttpClient(_api) { BaseAddress = new Uri("http://localhost:5165/") },
            tokens,
            new NewsSubscriptionApiClient(NullLogger<NewsSubscriptionApiClient>.Instance),
            _js.Object,
            _navigation,
            NullLogger<AuthLogoutService>.Instance);
        return (sut, tokens);
    }

    private void AssertSignedOutLocally(AuthTokenStore tokens)
    {
        Assert.Null(tokens.AccessToken);
        Assert.Null(tokens.RefreshToken);
        _localStorage.Verify(storage => storage.RemoveItemAsync("hermes.auth.refreshToken", It.IsAny<CancellationToken>()), Times.Once);
        Assert.Equal(SIGN_OUT_FUNCTION, Assert.Single(_js.Invocations).Arguments[0]);
    }

    /// <summary>
    /// Tests that a logout only ends this session (H8). Without the token, the API would sign out all devices.
    /// </summary>
    [Fact]
    public async Task AuthLogoutService_Should_SendCurrentRefreshToken_When_LoggingOut()
    {
        // Arrange
        (AuthLogoutService sut, AuthTokenStore tokens) = CreateSut();
        await tokens.PersistAsync("access-2", "refresh-2");

        // Act
        await sut.SignOutAndReloadAsync();

        // Assert
        Assert.Equal($$"""POST {{LOGOUT_URL}} {"refreshToken":"refresh-2"}""", Assert.Single(_api.Requests));
        AssertSignedOutLocally(tokens);
    }

    /// <summary>
    /// Tests that no request is sent without a refresh token, because it would sign out all devices. The local logout still works.
    /// </summary>
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("  ")]
    public async Task SignOutAndReloadAsync_Should_NotCallApi_When_RefreshTokenIsMissing(string? storedRefreshToken)
    {
        // Arrange
        (AuthLogoutService sut, AuthTokenStore tokens) = CreateSut(storedRefreshToken);

        // Act
        await sut.SignOutAndReloadAsync();

        // Assert
        Assert.Empty(_api.Requests);
        AssertSignedOutLocally(tokens);
    }

    /// <summary>
    /// Tests that the user can always sign out on this device, even if the API rejects the request or cannot be reached.
    /// </summary>
    [Theory]
    [InlineData(HttpStatusCode.Unauthorized, false)]
    [InlineData(HttpStatusCode.InternalServerError, false)]
    [InlineData(HttpStatusCode.NoContent, true)]
    public async Task SignOutAndReloadAsync_Should_SignOutLocally_When_ApiFails(HttpStatusCode statusCode, bool isOffline)
    {
        // Arrange
        _api.StatusCode = statusCode;
        _api.IsOffline = isOffline;
        (AuthLogoutService sut, AuthTokenStore tokens) = CreateSut();

        // Act
        await sut.SignOutAndReloadAsync();

        // Assert
        Assert.Single(_api.Requests);
        AssertSignedOutLocally(tokens);
    }

    /// <summary>
    /// Tests that signing out on all devices sends no refresh token and then signs out locally.
    /// </summary>
    [Fact]
    public async Task TrySignOutEverywhereAndReloadAsync_Should_EndAllSessions()
    {
        // Arrange
        (AuthLogoutService sut, AuthTokenStore tokens) = CreateSut();
        await tokens.EnsureLoadedFromStorageAsync();

        // Act
        bool success = await sut.TrySignOutEverywhereAndReloadAsync();

        // Assert
        Assert.True(success);
        Assert.Equal($$"""POST {{LOGOUT_URL}} {"refreshToken":null}""", Assert.Single(_api.Requests));
        AssertSignedOutLocally(tokens);
    }

    /// <summary>
    /// Tests that the user stays signed in if not all sessions could be ended. Otherwise, they would wrongly assume it worked.
    /// </summary>
    [Theory]
    [InlineData(HttpStatusCode.InternalServerError, false)]
    [InlineData(HttpStatusCode.NoContent, true)]
    public async Task TrySignOutEverywhereAndReloadAsync_Should_StaySignedIn_When_ApiFails(HttpStatusCode statusCode, bool isOffline)
    {
        // Arrange
        _api.StatusCode = statusCode;
        _api.IsOffline = isOffline;
        (AuthLogoutService sut, AuthTokenStore tokens) = CreateSut();
        await tokens.EnsureLoadedFromStorageAsync();

        // Act
        bool success = await sut.TrySignOutEverywhereAndReloadAsync();

        // Assert
        Assert.False(success);
        Assert.Equal("access-1", tokens.AccessToken);
        Assert.Equal("refresh-1", tokens.RefreshToken);
        _localStorage.Verify(storage => storage.RemoveItemAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
        Assert.Empty(_js.Invocations);
        Assert.Null(_navigation.LastNavigatedUri);
    }

    /// <summary>
    /// Tests that the login page is also loaded if the JavaScript function is not available.
    /// </summary>
    [Fact]
    public async Task SignOutAndReloadAsync_Should_LoadLoginPage_When_JavaScriptFails()
    {
        // Arrange
        _js.Setup(js => js.InvokeAsync<It.IsAnyType>(It.IsAny<string>(), It.IsAny<object?[]?>()))
            .Throws(new JSException("not available"));
        (AuthLogoutService sut, AuthTokenStore tokens) = CreateSut();

        // Act
        await sut.SignOutAndReloadAsync();

        // Assert
        AssertSignedOutLocally(tokens);
        Assert.Equal("/login", _navigation.LastNavigatedUri);
        Assert.True(_navigation.LastForceLoad);
    }
}

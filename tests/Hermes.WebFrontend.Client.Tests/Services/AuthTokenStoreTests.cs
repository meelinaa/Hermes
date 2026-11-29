using System.Security.Claims;
using Blazored.LocalStorage;
using Hermes.WebFrontend.Client.Services.Auth;
using Microsoft.AspNetCore.Components.Authorization;
using Moq;
using Xunit;

namespace Hermes.WebFrontend.Client.Tests.Services;

/// <summary>
/// Unit tests verifying when <see cref="AuthTokenStore"/> loads the tokens from the browser storage.
/// </summary>
public sealed class AuthTokenStoreTests
{
    // {"alg":"HS256","typ":"JWT"}.{"exp":9999999999,"sub":"1"}.signature
    private const string STORED_JWT = "eyJhbGciOiJIUzI1NiIsInR5cCI6IkpXVCJ9.eyJleHAiOjk5OTk5OTk5OTksInN1YiI6IjEifQ.signature";

    private readonly Mock<ILocalStorageService> _localStorage = new();

    /// <summary>Makes loading the stored access token wait until the test completes it.</summary>
    private TaskCompletionSource<string?> DelayAccessToken()
    {
        TaskCompletionSource<string?> accessToken = new();
        _localStorage.Setup(storage => storage.GetItemAsync<string>("hermes.auth.accessToken", It.IsAny<CancellationToken>()))
            .Returns(new ValueTask<string?>(accessToken.Task));
        return accessToken;
    }

    private void VerifyAccessTokenLoads(Times times) =>
        _localStorage.Verify(storage => storage.GetItemAsync<string>("hermes.auth.accessToken", It.IsAny<CancellationToken>()), times);

    /// <summary>
    /// Tests the app start after reloading a page: two components need the tokens at the same time. Both must wait for them (F21).
    /// Otherwise, the second one sees no tokens, and a signed-in user is sent to the login page and then to "/home".
    /// </summary>
    [Fact]
    public async Task EnsureLoadedFromStorageAsync_Should_WaitForRunningLoad_When_CalledInParallel()
    {
        // Arrange
        TaskCompletionSource<string?> storedToken = DelayAccessToken();
        AuthTokenStore sut = new(_localStorage.Object);
        using HermesAuthenticationStateProvider stateProvider = new(sut);

        // Act
        Task sessionCheck = sut.EnsureLoadedFromStorageAsync();
        Task<AuthenticationState> authenticationState = stateProvider.GetAuthenticationStateAsync();
        Assert.False(authenticationState.IsCompleted);
        storedToken.SetResult(STORED_JWT);
        await sessionCheck;
        ClaimsPrincipal user = (await authenticationState).User;

        // Assert
        Assert.True(user.Identity?.IsAuthenticated);
        VerifyAccessTokenLoads(Times.Once());
    }

    /// <summary>
    /// Tests that the tokens are only loaded once, but are loaded again after a logout.
    /// </summary>
    [Fact]
    public async Task EnsureLoadedFromStorageAsync_Should_LoadOnce_UntilTokensAreCleared()
    {
        // Arrange
        _localStorage.Setup(storage => storage.GetItemAsync<string>("hermes.auth.accessToken", It.IsAny<CancellationToken>()))
            .ReturnsAsync(STORED_JWT);
        AuthTokenStore sut = new(_localStorage.Object);

        // Act & Assert
        await sut.EnsureLoadedFromStorageAsync();
        await sut.EnsureLoadedFromStorageAsync();
        Assert.Equal(STORED_JWT, sut.AccessToken);
        VerifyAccessTokenLoads(Times.Once());

        await sut.ClearAsync();
        Assert.Null(sut.AccessToken);
        await sut.EnsureLoadedFromStorageAsync();
        Assert.Equal(STORED_JWT, sut.AccessToken);
        VerifyAccessTokenLoads(Times.Exactly(2));
    }

    /// <summary>
    /// Tests that a failed load is repeated the next time, for example because JavaScript was not available yet.
    /// </summary>
    [Fact]
    public async Task EnsureLoadedFromStorageAsync_Should_TryAgain_When_LoadingFailed()
    {
        // Arrange
        _localStorage.SetupSequence(storage => storage.GetItemAsync<string>("hermes.auth.accessToken", It.IsAny<CancellationToken>()))
            .Throws(new InvalidOperationException("JavaScript is not available"))
            .ReturnsAsync(STORED_JWT);
        AuthTokenStore sut = new(_localStorage.Object);

        // Act & Assert
        await sut.EnsureLoadedFromStorageAsync();
        Assert.Null(sut.AccessToken);

        await sut.EnsureLoadedFromStorageAsync();
        Assert.Equal(STORED_JWT, sut.AccessToken);
    }

    /// <summary>
    /// Tests that a login that finishes during the load is not overwritten with the old stored tokens.
    /// </summary>
    [Fact]
    public async Task EnsureLoadedFromStorageAsync_Should_KeepNewTokens_When_LoginFinishesFirst()
    {
        // Arrange
        TaskCompletionSource<string?> storedToken = DelayAccessToken();
        AuthTokenStore sut = new(_localStorage.Object);
        Task load = sut.EnsureLoadedFromStorageAsync();

        // Act
        await sut.PersistAsync("new-access", "new-refresh");
        storedToken.SetResult("old-access");
        await load;

        // Assert
        Assert.Equal("new-access", sut.AccessToken);
        Assert.Equal("new-refresh", sut.RefreshToken);
    }
}

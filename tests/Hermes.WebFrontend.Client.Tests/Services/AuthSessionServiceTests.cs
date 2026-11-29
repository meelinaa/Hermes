using System.Net;
using Hermes.WebFrontend.Client.Services.Auth;
using Hermes.WebFrontend.Client.Tests.Infrastructure;
using Xunit;

namespace Hermes.WebFrontend.Client.Tests.Services;

/// <summary>
/// Unit tests verifying when <see cref="AuthSessionService"/> renews the tokens, keeps them, or signs the user out.
/// </summary>
public sealed class AuthSessionServiceTests
{
    private static readonly string _expiredToken = TestJwt.ExpiringIn(TimeSpan.FromMinutes(-5));

    /// <summary>
    /// Failures that do not mean the session has ended. For example, 429 can be caused by other users in the same network,
    /// and a Wi-Fi login page can return status 200 with HTML.
    /// </summary>
    public static TheoryData<string> TemporaryFailures => ["offline", "timeout", "404", "429", "500", "503", "html", "empty", "no-tokens"];

    private static Task<HttpResponseMessage> Fail(string failure) => failure switch
    {
        "offline" => throw new HttpRequestException("Failed to fetch"),
        "timeout" => throw new TaskCanceledException("The request timed out."),
        "html" => Task.FromResult(FakeSessionApi.Json(HttpStatusCode.OK, "<html>Please sign in to the Wi-Fi</html>")),
        "empty" => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)),
        "no-tokens" => Task.FromResult(FakeSessionApi.Json(HttpStatusCode.OK, "{}")),
        _ => Task.FromResult(new HttpResponseMessage((HttpStatusCode)int.Parse(failure)))
    };

    /// <summary>
    /// Tests that a temporary failure keeps the user signed in (F22), and the next attempt renews the session with the same token.
    /// </summary>
    [Theory]
    [MemberData(nameof(TemporaryFailures))]
    public async Task EnsureSessionAsync_Should_KeepTokensAndRetry_When_RefreshFailsTemporarily(string failure)
    {
        // Arrange
        FakeSessionApi api = new(_expiredToken, "refresh-1") { Respond = _ => Fail(failure) };

        // Act & Assert: outage
        Assert.False(await api.Session.EnsureSessionAsync());
        Assert.Equal(_expiredToken, api.Tokens.AccessToken);
        Assert.Equal("refresh-1", api.Tokens.RefreshToken);
        Assert.Equal("refresh-1", api.StoredRefreshToken);

        // Act & Assert: API available again
        api.Respond = _ => Task.FromResult(FakeSessionApi.NewTokens());
        Assert.True(await api.Session.EnsureSessionAsync());
        Assert.Equal(["refresh-1", "refresh-1"], api.SentRefreshTokens);
        Assert.Equal("refresh-2", api.Tokens.RefreshToken);
        Assert.Equal("refresh-2", api.StoredRefreshToken);
    }

    /// <summary>
    /// Tests that the user is signed out if the API rejects the refresh token, for example after signing out on all devices.
    /// </summary>
    [Fact]
    public async Task EnsureSessionAsync_Should_SignOut_When_ApiRejectsRefreshToken()
    {
        // Arrange
        FakeSessionApi api = new(_expiredToken, "refresh-1")
        {
            Respond = _ => Task.FromResult(new HttpResponseMessage(HttpStatusCode.Unauthorized))
        };

        // Act
        bool usable = await api.Session.EnsureSessionAsync();

        // Assert
        Assert.False(usable);
        Assert.Null(api.Tokens.AccessToken);
        Assert.Null(api.Tokens.RefreshToken);
        Assert.Null(api.StoredRefreshToken);
    }

    /// <summary>
    /// Tests that a refresh finishes even if the request that triggered it is canceled. The API has already replaced the token,
    /// so using the old one again would look like theft and end the session.
    /// </summary>
    [Fact]
    public async Task EnsureSessionAsync_Should_FinishRefresh_When_CallerCancels()
    {
        // Arrange
        using CancellationTokenSource caller = new();
        FakeSessionApi api = new(_expiredToken, "refresh-1");
        api.Respond = async refreshCancellation =>
        {
            await caller.CancelAsync();
            refreshCancellation.ThrowIfCancellationRequested();
            return FakeSessionApi.NewTokens();
        };

        // Act
        bool usable = await api.Session.EnsureSessionAsync(caller.Token);

        // Assert
        Assert.True(usable);
        Assert.Equal("refresh-2", api.Tokens.RefreshToken);
        Assert.Equal("refresh-2", api.StoredRefreshToken);
    }

    /// <summary>
    /// Tests that the access token is renewed shortly before it expires, but not earlier.
    /// </summary>
    [Theory]
    [InlineData(10, 0)]
    [InlineData(1, 1)]
    [InlineData(-1, 1)]
    public async Task EnsureSessionAsync_Should_OnlyRefresh_When_AccessTokenExpiresSoon(int expiresInMinutes, int expectedRefreshes)
    {
        // Arrange
        FakeSessionApi api = new(TestJwt.ExpiringIn(TimeSpan.FromMinutes(expiresInMinutes)), "refresh-1");

        // Act
        bool usable = await api.Session.EnsureSessionAsync();

        // Assert
        Assert.True(usable);
        Assert.Equal(expectedRefreshes, api.SentRefreshTokens.Count);
    }

    /// <summary>
    /// Tests that parallel requests share one refresh. Each token can only be used once, so a second refresh would end the session.
    /// </summary>
    [Fact]
    public async Task EnsureSessionAsync_Should_RefreshOnce_When_CalledConcurrently()
    {
        // Arrange
        TaskCompletionSource<HttpResponseMessage> response = new(TaskCreationOptions.RunContinuationsAsynchronously);
        FakeSessionApi api = new(_expiredToken, "refresh-1") { Respond = _ => response.Task };

        // Act
        Task<bool>[] calls = [.. Enumerable.Range(0, 5).Select(_ => api.Session.EnsureSessionAsync())];
        response.SetResult(FakeSessionApi.NewTokens());
        bool[] results = await Task.WhenAll(calls);

        // Assert
        Assert.All(results, Assert.True);
        Assert.Equal(["refresh-1"], api.SentRefreshTokens);
    }

    /// <summary>
    /// Tests that the user is signed out after the idle time, but not before. The default is seven days.
    /// </summary>
    [Theory]
    [InlineData(8, false)]
    [InlineData(6, true)]
    public async Task EnsureSessionAsync_Should_Clear_When_IdleTimeoutExceeded(int idleDays, bool expectedSignedIn)
    {
        // Arrange
        FakeSessionApi api = new(_expiredToken, "refresh-1", lastActivity: DateTimeOffset.UtcNow.AddDays(-idleDays));

        // Act
        bool usable = await api.Session.EnsureSessionAsync();

        // Assert
        Assert.Equal(expectedSignedIn, usable);
        Assert.Equal(expectedSignedIn, api.Tokens.AccessToken is not null);
        Assert.Equal(expectedSignedIn ? 1 : 0, api.SentRefreshTokens.Count);
    }

    /// <summary>
    /// Tests that an expired session cannot be continued without a refresh token.
    /// </summary>
    [Theory]
    [InlineData(null)]
    [InlineData("  ")]
    public async Task EnsureSessionAsync_Should_SignOut_When_ExpiredWithoutRefreshToken(string? refreshToken)
    {
        // Arrange
        FakeSessionApi api = new(_expiredToken, refreshToken);

        // Act
        bool usable = await api.Session.EnsureSessionAsync();

        // Assert
        Assert.False(usable);
        Assert.Null(api.Tokens.AccessToken);
        Assert.Empty(api.SentRefreshTokens);
    }

    /// <summary>
    /// Tests that nothing happens if the user is signed out.
    /// </summary>
    [Fact]
    public async Task EnsureSessionAsync_Should_ReturnFalse_When_SignedOut()
    {
        // Arrange
        FakeSessionApi api = new(accessToken: null, refreshToken: null);

        // Act & Assert
        Assert.False(await api.Session.EnsureSessionAsync());
        Assert.Empty(api.SentRefreshTokens);
    }
}

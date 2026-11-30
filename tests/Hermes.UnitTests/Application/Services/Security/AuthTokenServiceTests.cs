using FluentResults;
using Hermes.Application.DTOs.Security;
using Hermes.Application.Errors;
using Hermes.Application.Options.Auth;
using Hermes.Application.Ports.Inbound;
using Hermes.Application.Services.Security;
using Hermes.Domain.Entities;
using Hermes.Domain.ValueObjects;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using Moq;
using Xunit;
using Hermes.Application.Ports.Outbound.Persistence;
using Hermes.Application.Ports.Outbound.Security;

namespace Hermes.UnitTests.Application.Services.Security;

/// <summary>
/// Contains unit tests for <see cref="AuthTokenService"/>, validating token issuance,
/// cryptographically secure refresh token rotation, replay attack family revocation, and user session invalidation.
/// </summary>
public sealed class AuthTokenServiceTests
{
    /// <summary>
    /// Helper method to instantiate <see cref="AuthTokenService"/> with mocked dependencies and optional custom time/logger.
    /// </summary>
    private static AuthTokenService CreateSut(
        Mock<IRefreshTokenRepository> db,
        Mock<IJwtTokenProvider> jwt,
        Mock<ILogger<AuthTokenService>>? logger = null,
        JwtOptions? options = null,
        TimeProvider? timeProvider = null)
    {
        JwtOptions jwtOptions = options ?? new JwtOptions { RefreshTokenDays = 14 };
        jwtOptions.SigningKey ??= "unit-test-signing-key-with-more-than-32-characters";
        return new AuthTokenService(
            db.Object,
            jwt.Object,
            Options.Create(jwtOptions),
            timeProvider ?? TimeProvider.System,
            logger?.Object ?? Mock.Of<ILogger<AuthTokenService>>());
    }

    /// <summary>
    /// Tests that <see cref="AuthTokenService.IssueTokensAsync"/> generates a JWT access token,
    /// persists a SHA-256 hashed refresh token with the configured validity, and returns plaintext tokens.
    /// </summary>
    [Fact]
    public async Task IssueTokensAsync_Should_PersistHashedRefresh_AndReturnPlainOnce()
    {
        // Arrange
        Mock<IRefreshTokenRepository> db = new();
        Mock<IJwtTokenProvider> jwt = new();
        jwt.Setup(tokenIssuer => tokenIssuer.Issue(new UserId(3), "a@test.example", "Alice"))
            .Returns(new JwtAccessTokenResultDto("access-jwt", DateTimeOffset.UtcNow.AddMinutes(30)));

        RefreshToken? captured = null;
        db.Setup(dataStore => dataStore.AddRefreshTokenAsync(It.IsAny<RefreshToken>(), It.IsAny<CancellationToken>()))
            .Callback<RefreshToken, CancellationToken>((row, _) => captured = row)
            .Returns(ValueTask.CompletedTask);

        AuthTokenService sut = CreateSut(db, jwt);

        // Act
        Result<AuthTokensResultDto> result = await sut.IssueTokensAsync(new UserId(3), "a@test.example", "Alice", passwordVersion: 4);

        // Assert
        Assert.True(result.IsSuccess);
        Assert.Equal("access-jwt", result.Value.AccessToken);
        Assert.False(string.IsNullOrEmpty(result.Value.RefreshToken));
        Assert.NotNull(captured);
        Assert.Equal((new UserId(3), 4), (captured!.UserId, captured.PasswordVersion));
        Assert.Equal(RefreshTokenHashUtility.Hash(result.Value.RefreshToken), captured.TokenHash);
        jwt.Verify(tokenIssuer => tokenIssuer.Issue(new UserId(3), "a@test.example", "Alice"), Times.Once);
        db.Verify(dataStore => dataStore.AddRefreshTokenAsync(captured, It.IsAny<CancellationToken>()), Times.Once);
    }

    /// <summary>
    /// Tests that <see cref="AuthTokenService.IssueTokensAsync"/> fails when a non-positive user ID is supplied.
    /// </summary>
    [Theory]
    [InlineData(0)]
    [InlineData(-3)]
    public async Task IssueTokensAsync_Should_RejectNonPositiveUserId(int invalidUserId)
    {
        // Arrange
        AuthTokenService sut = CreateSut(new Mock<IRefreshTokenRepository>(), new Mock<IJwtTokenProvider>());

        // Act
        Result<AuthTokensResultDto> result = await sut.IssueTokensAsync(
            new UserId(invalidUserId), "a@test.dev", "X", passwordVersion: 0);

        // Assert
        Assert.True(result.IsFailed);
        Assert.Contains("User ID must be positive", result.Errors[0].Message);
    }

    /// <summary>
    /// Tests that <see cref="AuthTokenService.RotateAsync"/> rejects null, empty, or whitespace tokens
    /// without querying the repository to protect against timing attacks.
    /// </summary>
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public async Task RotateAsync_Should_NotTouchDatabase_WhenPlainMissingOrWhitespace(string? blankToken)
    {
        // Arrange
        Mock<IRefreshTokenRepository> db = new();
        AuthTokenService sut = CreateSut(db, new Mock<IJwtTokenProvider>());

        // Act
        Result<AuthTokensResultDto> result = await sut.RotateAsync(blankToken!);

        // Assert
        Assert.True(result.IsFailed);
        Assert.IsType<InvalidCredentialsError>(result.Errors.First());
        db.Verify(dataStore => dataStore.GetRefreshTokenByHashAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    /// <summary>
    /// Tests that <see cref="AuthTokenService.RotateAsync"/> fails with <see cref="InvalidCredentialsError"/>
    /// when the token hash is not found in the persistence store.
    /// </summary>
    [Fact]
    public async Task RotateAsync_Should_ReturnInvalidCredentials_WhenNoRefreshMatchesHash()
    {
        // Arrange
        Mock<IRefreshTokenRepository> db = new();
        db.Setup(dataStore => dataStore.GetRefreshTokenByHashAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((RefreshToken?)null);
        AuthTokenService sut = CreateSut(db, new Mock<IJwtTokenProvider>());

        // Act
        Result<AuthTokensResultDto> result = await sut.RotateAsync("orphan-plain");

        // Assert
        Assert.True(result.IsFailed);
        Assert.IsType<InvalidCredentialsError>(result.Errors.First());
        db.Verify(dataStore => dataStore.CompleteRefreshRotationAsync(It.IsAny<RefreshToken>(), It.IsAny<RefreshToken>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    /// <summary>
    /// Tests that <see cref="AuthTokenService.RotateAsync"/> fails when the loaded refresh token
    /// lacks an associated user navigation entity.
    /// </summary>
    [Fact]
    public async Task RotateAsync_Should_Abort_WhenStoredSessionHasNoUserNavigation()
    {
        // Arrange
        string plain = "token";
        string hash = RefreshTokenHashUtility.Hash(plain);
        Mock<IRefreshTokenRepository> db = new();
        RefreshToken row = RefreshToken.Create(new UserId(1), hash, DateTime.UtcNow.AddDays(1), DateTime.UtcNow);
        typeof(RefreshToken).GetProperty("User")!.SetValue(row, null);
        db.Setup(dataStore => dataStore.GetRefreshTokenByHashAsync(hash, It.IsAny<CancellationToken>()))
            .ReturnsAsync(row);
        Mock<IJwtTokenProvider> jwt = new();
        AuthTokenService sut = CreateSut(db, jwt);

        // Act
        Result<AuthTokensResultDto> result = await sut.RotateAsync(plain);

        // Assert
        Assert.True(result.IsFailed);
        Assert.IsType<InvalidCredentialsError>(result.Errors.First());
        jwt.Verify(tokenIssuer => tokenIssuer.Issue(It.IsAny<UserId>(), It.IsAny<string?>(), It.IsAny<string?>()), Times.Never);
        db.Verify(dataStore => dataStore.CompleteRefreshRotationAsync(It.IsAny<RefreshToken>(), It.IsAny<RefreshToken>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    /// <summary>
    /// Tests that <see cref="AuthTokenService.RotateAsync"/> completes successful token rotation,
    /// invalidating the previous refresh token and issuing a new JWT and refresh token pair.
    /// </summary>
    [Fact]
    public async Task RotateAsync_Should_CompleteRotation_WithNewRefreshMaterial_AndIssueJwt()
    {
        // Arrange
        string plainOld = "old-refresh-plain";
        string hashOld = RefreshTokenHashUtility.Hash(plainOld);
        RefreshToken oldRow = RefreshToken.Create(
            new UserId(7),
            hashOld,
            DateTime.UtcNow.AddDays(1),
            DateTime.UtcNow);
        typeof(RefreshToken).GetProperty("Id")!.SetValue(oldRow, 10);
        typeof(RefreshToken).GetProperty("User")!.SetValue(oldRow, new User { Id = new UserId(7), Email = Email.Parse("u@example.org"), Name = "Uwe" });

        Mock<IRefreshTokenRepository> db = new();
        db.Setup(dataStore => dataStore.GetRefreshTokenByHashAsync(hashOld, It.IsAny<CancellationToken>()))
            .ReturnsAsync(oldRow);
        db.Setup(dataStore => dataStore.CompleteRefreshRotationAsync(
                It.IsAny<RefreshToken>(),
                It.IsAny<RefreshToken>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(true);

        Mock<IJwtTokenProvider> jwt = new();
        jwt.Setup(tokenIssuer => tokenIssuer.Issue(new UserId(7), "u@example.org", "Uwe"))
            .Returns(new JwtAccessTokenResultDto("new-access", DateTimeOffset.UtcNow.AddMinutes(20)));

        AuthTokenService sut = CreateSut(db, jwt);

        // Act
        Result<AuthTokensResultDto> result = await sut.RotateAsync(plainOld);

        // Assert
        Assert.True(result.IsSuccess);
        Assert.Equal("new-access", result.Value.AccessToken);
        Assert.False(string.IsNullOrEmpty(result.Value.RefreshToken));

        jwt.Verify(tokenIssuer => tokenIssuer.Issue(new UserId(7), "u@example.org", "Uwe"), Times.Once);
        db.Verify(
            dataStore => dataStore.CompleteRefreshRotationAsync(
                oldRow,
                It.Is<RefreshToken>(nr => nr.UserId == new UserId(7) && nr.TokenHash == RefreshTokenHashUtility.Hash(result.Value.RefreshToken)),
                It.IsAny<CancellationToken>()),
            Times.Once);
    }

    /// <summary>
    /// Tests that even the first refresh token never remains valid longer than the session (L20).
    /// </summary>
    [Theory]
    [InlineData(30, 7, 7)]
    [InlineData(7, 30, 7)]
    public async Task IssueTokensAsync_Should_NotExceedSessionLifetime(int refreshTokenDays, int maxSessionDays, int expectedDays)
    {
        // Arrange
        FakeTimeProvider time = new(new DateTimeOffset(2026, 11, 30, 12, 0, 0, TimeSpan.Zero));
        RefreshToken? stored = null;
        Mock<IRefreshTokenRepository> db = new();
        db.Setup(store => store.AddRefreshTokenAsync(It.IsAny<RefreshToken>(), It.IsAny<CancellationToken>()))
            .Callback((RefreshToken token, CancellationToken _) => stored = token)
            .Returns(ValueTask.CompletedTask);
        Mock<IJwtTokenProvider> jwt = new();
        jwt.Setup(issuer => issuer.Issue(new UserId(7), "u@example.org", "Uwe"))
            .Returns(new JwtAccessTokenResultDto("access", time.GetUtcNow().AddMinutes(15)));
        JwtOptions options = new() { RefreshTokenDays = refreshTokenDays, MaxSessionDays = maxSessionDays };

        // Act
        Result<AuthTokensResultDto> result = await CreateSut(db, jwt, options: options, timeProvider: time)
            .IssueTokensAsync(new UserId(7), "u@example.org", "Uwe", passwordVersion: 0);

        // Assert
        DateTimeOffset expected = time.GetUtcNow().AddDays(expectedDays);
        Assert.Equal((expected.UtcDateTime, expected), (stored!.ExpiresAt, result.Value.RefreshTokenExpiresAtUtc));
        Assert.Equal(time.GetUtcNow().AddDays(maxSessionDays).UtcDateTime, stored.AbsoluteExpiresAt);
    }

    /// <summary>
    /// Tests that a replaced token returns the same successor again for less than 30 seconds (M6), but only if it is still
    /// valid, e.g. not after signing out. Otherwise, the whole session ends.
    /// </summary>
    [Theory]
    [InlineData(29, true, true)]
    [InlineData(30, true, false)]
    [InlineData(1, false, false)]
    public async Task RotateAsync_Should_ReturnSameSuccessor_OnlyForShortTime(int seconds, bool isSuccessorActive, bool isAllowed)
    {
        // Arrange: the first call returns the successor, which is then stored
        FakeTimeProvider time = new(new DateTimeOffset(2026, 11, 30, 12, 0, 0, TimeSpan.Zero));
        DateTime now = time.GetUtcNow().UtcDateTime;
        RefreshToken old = CreateToken("old-token", now, id: 10);
        RefreshToken? successor = null;
        Mock<IRefreshTokenRepository> db = new();
        db.Setup(store => store.GetRefreshTokenByHashAsync(old.TokenHash, It.IsAny<CancellationToken>())).ReturnsAsync(old);
        db.Setup(store => store.CompleteRefreshRotationAsync(old, It.IsAny<RefreshToken>(), It.IsAny<CancellationToken>()))
            .Callback((RefreshToken _, RefreshToken newToken, CancellationToken _) => successor = newToken)
            .ReturnsAsync(true);
        db.Setup(store => store.GetAllRefreshTokensForUserAsync(old.UserId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(() => [old, successor!]);
        Mock<IJwtTokenProvider> jwt = new();
        jwt.Setup(issuer => issuer.Issue(old.UserId, "u@example.org", "Uwe"))
            .Returns(new JwtAccessTokenResultDto("access", DateTimeOffset.UtcNow.AddMinutes(15)));
        AuthTokenService sut = CreateSut(db, jwt, timeProvider: time);
        string successorPlain = (await sut.RotateAsync("old-token")).Value.RefreshToken;
        SetId(successor!, 20);
        old.Revoke(now, replacedByTokenId: 20);
        if (!isSuccessorActive)
            successor!.Revoke(now);
        db.Setup(store => store.GetRefreshTokenByHashAsync(successor!.TokenHash, It.IsAny<CancellationToken>())).ReturnsAsync(successor);

        // Act
        time.Advance(TimeSpan.FromSeconds(seconds));
        Result<AuthTokensResultDto> result = await sut.RotateAsync("old-token");

        // Assert
        Assert.Equal(RefreshTokenHashUtility.Hash(successorPlain), successor!.TokenHash);
        Assert.Equal((isAllowed, !isAllowed), (result.IsSuccess, successor.IsRevoked));
        if (isAllowed)
            Assert.Equal(successorPlain, result.Value.RefreshToken);
    }

    /// <summary>
    /// Tests that the successor cannot be calculated without the secret key. Otherwise, anyone who steals a token could
    /// also calculate all tokens that replace it.
    /// </summary>
    [Fact]
    public async Task RotateAsync_Should_CalculateSuccessorWithSecretKey()
    {
        async Task<string> GetSuccessorAsync(string signingKey, string token)
        {
            RefreshToken old = CreateToken(token, DateTime.UtcNow, id: 10);
            Mock<IRefreshTokenRepository> db = new();
            db.Setup(store => store.GetRefreshTokenByHashAsync(old.TokenHash, It.IsAny<CancellationToken>())).ReturnsAsync(old);
            db.Setup(store => store.CompleteRefreshRotationAsync(old, It.IsAny<RefreshToken>(), It.IsAny<CancellationToken>())).ReturnsAsync(true);
            Mock<IJwtTokenProvider> jwt = new();
            jwt.Setup(issuer => issuer.Issue(old.UserId, "u@example.org", "Uwe"))
                .Returns(new JwtAccessTokenResultDto("access", DateTimeOffset.UtcNow.AddMinutes(15)));
            return (await CreateSut(db, jwt, options: new JwtOptions { SigningKey = signingKey }).RotateAsync(token)).Value.RefreshToken;
        }

        string key = new('a', 32);
        string successor = await GetSuccessorAsync(key, "token");

        Assert.Equal(successor, await GetSuccessorAsync(key, "token"));
        Assert.NotEqual(successor, await GetSuccessorAsync(new string('b', 32), "token"));
        Assert.NotEqual(successor, await GetSuccessorAsync(key, "other-token"));
        Assert.Equal(64, Convert.FromBase64String(successor).Length);
    }

    /// <summary>
    /// Tests that a new password ends the session (M30). Otherwise, it stays valid for the same password as before. This
    /// does not count as a stolen token, even if it has already been replaced.
    /// </summary>
    [Theory]
    [InlineData(4, false, true)]
    [InlineData(5, false, false)]
    [InlineData(5, true, false)]
    public async Task RotateAsync_Should_FailForNewPassword(int passwordVersion, bool isReplaced, bool isAllowed)
    {
        // Arrange
        DateTime now = DateTime.UtcNow;
        RefreshToken old = CreateToken("old-token", now, id: 10, sessionPasswordVersion: 4, passwordVersion);
        if (isReplaced)
            old.Revoke(now.AddHours(-1), replacedByTokenId: 20);
        RefreshToken? successor = null;
        Mock<IRefreshTokenRepository> db = new();
        db.Setup(store => store.GetRefreshTokenByHashAsync(old.TokenHash, It.IsAny<CancellationToken>())).ReturnsAsync(old);
        db.Setup(store => store.CompleteRefreshRotationAsync(old, It.IsAny<RefreshToken>(), It.IsAny<CancellationToken>()))
            .Callback((RefreshToken _, RefreshToken newToken, CancellationToken _) => successor = newToken)
            .ReturnsAsync(true);
        Mock<IJwtTokenProvider> jwt = new();
        jwt.Setup(issuer => issuer.Issue(old.UserId, "u@example.org", "Uwe"))
            .Returns(new JwtAccessTokenResultDto("access", now.AddMinutes(15)));

        // Act
        Result<AuthTokensResultDto> result = await CreateSut(db, jwt).RotateAsync("old-token");

        // Assert
        Assert.Equal(isAllowed ? null : typeof(InvalidCredentialsError), result.Errors.SingleOrDefault()?.GetType());
        Assert.Equal(isAllowed ? 4 : null, successor?.PasswordVersion);
    }

    private static RefreshToken CreateToken(
        string plain, DateTime now, int id, int sessionPasswordVersion = 0, int userPasswordVersion = 0)
    {
        RefreshToken token = RefreshToken.Create(
            new UserId(7), RefreshTokenHashUtility.Hash(plain), now.AddDays(7), now, passwordVersion: sessionPasswordVersion);
        SetId(token, id);
        User user = new()
        {
            Id = new UserId(7), Email = Email.Parse("u@example.org"), Name = "Uwe", PasswordVersion = userPasswordVersion
        };
        typeof(RefreshToken).GetProperty(nameof(RefreshToken.User))!.SetValue(token, user);
        return token;
    }

    private static void SetId(RefreshToken token, int id) =>
        typeof(RefreshToken).GetProperty(nameof(RefreshToken.Id))!.SetValue(token, id);

    /// <summary>
    /// Tests that <see cref="AuthTokenService.RotateAsync"/> returns <see cref="TokenCompromisedError"/>
    /// when a concurrency race occurs and <see cref="IRefreshTokenRepository.CompleteRefreshRotationAsync"/> returns false.
    /// </summary>
    [Fact]
    public async Task RotateAsync_Should_ReturnTokenCompromisedError_WhenRotationConflictOccurs()
    {
        // Arrange
        string plainOld = "concurrent-loser";
        string hashOld = RefreshTokenHashUtility.Hash(plainOld);
        RefreshToken oldRow = RefreshToken.Create(
            new UserId(7),
            hashOld,
            DateTime.UtcNow.AddDays(1),
            DateTime.UtcNow);
        typeof(RefreshToken).GetProperty("Id")!.SetValue(oldRow, 99);
        typeof(RefreshToken).GetProperty("User")!.SetValue(oldRow, new User { Id = new UserId(7), Email = Email.Parse("u@example.org"), Name = "Uwe" });

        Mock<IRefreshTokenRepository> db = new();
        db.Setup(dataStore => dataStore.GetRefreshTokenByHashAsync(hashOld, It.IsAny<CancellationToken>()))
            .ReturnsAsync(oldRow);
        db.Setup(dataStore => dataStore.CompleteRefreshRotationAsync(
                It.IsAny<RefreshToken>(),
                It.IsAny<RefreshToken>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(false);

        Mock<IJwtTokenProvider> jwt = new();
        AuthTokenService sut = CreateSut(db, jwt);

        // Act
        Result<AuthTokensResultDto> result = await sut.RotateAsync(plainOld);

        // Assert
        Assert.True(result.IsFailed);
        Assert.IsType<TokenCompromisedError>(result.Errors.First());
        Assert.Contains("Token rotation conflict", result.Errors.First().Message);
        jwt.Verify(tokenIssuer => tokenIssuer.Issue(It.IsAny<UserId>(), It.IsAny<string?>(), It.IsAny<string?>()), Times.Never);
    }

    /// <summary>
    /// Tests that <see cref="AuthTokenService.RotateAsync"/> detects replay attacks when an already revoked token is used,
    /// traverses the successor graph, revokes the entire token family, and fails with <see cref="TokenCompromisedError"/>.
    /// </summary>
    [Fact]
    public async Task RotateAsync_Should_DetectReplay_AndRevokeFullTokenFamilyHierarchy()
    {
        // Arrange
        var now = new DateTime(2026, 8, 16, 12, 0, 0, DateTimeKind.Utc);
        var timeProvider = new FakeTimeProvider(now);

        string plainOld = "revoked-compromised-token";
        string hashOld = RefreshTokenHashUtility.Hash(plainOld);

        // Compromised Token 1 (Id 10, Replaced by 20)
        RefreshToken token1 = RefreshToken.Create(new UserId(7), hashOld, now.AddDays(7), now.AddDays(-2));
        typeof(RefreshToken).GetProperty("Id")!.SetValue(token1, 10);
        token1.Revoke(now.AddDays(-1), replacedByTokenId: 20);
        typeof(RefreshToken).GetProperty("User")!.SetValue(token1, new User { Id = new UserId(7), Email = Email.Parse("u@example.org"), Name = "Uwe" });

        // Successor Token 2 (Id 20, Replaced by 30)
        RefreshToken token2 = RefreshToken.Create(new UserId(7), "hash2", now.AddDays(7), now.AddDays(-1));
        typeof(RefreshToken).GetProperty("Id")!.SetValue(token2, 20);
        token2.Revoke(now.AddHours(-2), replacedByTokenId: 30);

        // Active Successor Token 3 (Id 30, Unrevoked)
        RefreshToken token3 = RefreshToken.Create(new UserId(7), "hash3", now.AddDays(7), now.AddHours(-2));
        typeof(RefreshToken).GetProperty("Id")!.SetValue(token3, 30);

        Mock<IRefreshTokenRepository> db = new();
        db.Setup(dataStore => dataStore.GetRefreshTokenByHashAsync(hashOld, It.IsAny<CancellationToken>()))
            .ReturnsAsync(token1);
        db.Setup(dataStore => dataStore.GetAllRefreshTokensForUserAsync(new UserId(7), It.IsAny<CancellationToken>()))
            .ReturnsAsync([token1, token2, token3]);
        db.Setup(dataStore => dataStore.UpdateTokensAsync(It.IsAny<CancellationToken>()))
            .Returns(ValueTask.CompletedTask);

        Mock<ILogger<AuthTokenService>> logger = new();
        Mock<IJwtTokenProvider> jwt = new();

        AuthTokenService sut = CreateSut(db, jwt, logger, timeProvider: timeProvider);

        // Act
        Result<AuthTokensResultDto> result = await sut.RotateAsync(plainOld);

        // Assert
        Assert.True(result.IsFailed);
        Assert.IsType<TokenCompromisedError>(result.Errors.First());
        Assert.Contains("Token family revoked", result.Errors.First().Message);

        // Verify that active token3 in the chain is now revoked
        Assert.True(token3.IsRevoked);
        Assert.Equal(now, token3.RevokedAt);
        db.Verify(dataStore => dataStore.UpdateTokensAsync(It.IsAny<CancellationToken>()), Times.Once);
        db.Verify(dataStore => dataStore.CompleteRefreshRotationAsync(It.IsAny<RefreshToken>(), It.IsAny<RefreshToken>(), It.IsAny<CancellationToken>()), Times.Never);
        jwt.Verify(tokenIssuer => tokenIssuer.Issue(It.IsAny<UserId>(), It.IsAny<string?>(), It.IsAny<string?>()), Times.Never);
    }

    /// <summary>
    /// Tests that <see cref="AuthTokenService.RotateAsync"/> fails with <see cref="InvalidCredentialsError"/>
    /// when the presented token is expired.
    /// </summary>
    [Fact]
    public async Task RotateAsync_Should_FailWithInvalidCredentials_WhenTokenExpired()
    {
        // Arrange
        var now = new DateTime(2026, 8, 16, 12, 0, 0, DateTimeKind.Utc);
        var timeProvider = new FakeTimeProvider(now);

        string plainOld = "expired-refresh-plain";
        string hashOld = RefreshTokenHashUtility.Hash(plainOld);
        RefreshToken oldRow = RefreshToken.Create(
            new UserId(8),
            hashOld,
            now.AddMinutes(-10),
            now.AddDays(-15));
        typeof(RefreshToken).GetProperty("Id")!.SetValue(oldRow, 11);
        typeof(RefreshToken).GetProperty("User")!.SetValue(oldRow, new User { Id = new UserId(8), Email = Email.Parse("e@example.org"), Name = "E" });

        Mock<IRefreshTokenRepository> db = new();
        db.Setup(dataStore => dataStore.GetRefreshTokenByHashAsync(hashOld, It.IsAny<CancellationToken>()))
            .ReturnsAsync(oldRow);

        AuthTokenService sut = CreateSut(db, new Mock<IJwtTokenProvider>(), timeProvider: timeProvider);

        // Act
        Result<AuthTokensResultDto> result = await sut.RotateAsync(plainOld);

        // Assert
        Assert.True(result.IsFailed);
        Assert.IsType<InvalidCredentialsError>(result.Errors.First());
        db.Verify(dataStore => dataStore.CompleteRefreshRotationAsync(It.IsAny<RefreshToken>(), It.IsAny<RefreshToken>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    /// <summary>
    /// Tests that <see cref="AuthTokenService.TryRevokeRefreshForUserAsync"/> fails when passed null or whitespace.
    /// </summary>
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public async Task TryRevokeRefreshForUserAsync_Should_Fail_WhenTokenBlank(string? blankToken)
    {
        // Arrange
        Mock<IRefreshTokenRepository> db = new();
        AuthTokenService sut = CreateSut(db, new Mock<IJwtTokenProvider>());

        // Act
        Result result = await sut.TryRevokeRefreshForUserAsync(blankToken!, new UserId(1));

        // Assert
        Assert.True(result.IsFailed);
        Assert.Contains("Refresh token cannot be empty", result.Errors.First().Message);
        db.Verify(store => store.TryRevokeSessionAsync(It.IsAny<UserId>(), It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    /// <summary>
    /// Tests that <see cref="AuthTokenService.TryRevokeRefreshForUserAsync"/> fails when the user has no such token.
    /// </summary>
    [Fact]
    public async Task TryRevokeRefreshForUserAsync_Should_Fail_WhenTokenNotFound()
    {
        // Arrange
        Mock<IRefreshTokenRepository> db = new();
        db.Setup(store => store.TryRevokeSessionAsync(It.IsAny<UserId>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(false);
        AuthTokenService sut = CreateSut(db, new Mock<IJwtTokenProvider>());

        // Act
        Result result = await sut.TryRevokeRefreshForUserAsync("unknown-token", new UserId(1));

        // Assert
        Assert.True(result.IsFailed);
        Assert.Contains("Token not found", result.Errors.First().Message);
        db.Verify(store => store.RevokeAllRefreshTokensForUserAsync(It.IsAny<UserId>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    /// <summary>
    /// Tests that <see cref="AuthTokenService.TryRevokeRefreshForUserAsync"/> only ends the session the token belongs to,
    /// and only looks it up for the authenticated user.
    /// </summary>
    [Fact]
    public async Task TryRevokeRefreshForUserAsync_Should_EndOnlySessionOfToken()
    {
        // Arrange
        Mock<IRefreshTokenRepository> db = new();
        db.Setup(store => store.TryRevokeSessionAsync(new UserId(12), RefreshTokenHashUtility.Hash("secret"), It.IsAny<CancellationToken>()))
            .ReturnsAsync(true);
        AuthTokenService sut = CreateSut(db, new Mock<IJwtTokenProvider>());

        // Act
        Result result = await sut.TryRevokeRefreshForUserAsync(" secret ", new UserId(12));

        // Assert
        Assert.True(result.IsSuccess);
        db.Verify(store => store.RevokeAllRefreshTokensForUserAsync(It.IsAny<UserId>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    /// <summary>
    /// Tests that <see cref="AuthTokenService.RevokeAllForUserAsync"/> delegates mass session invalidation
    /// to the underlying repository.
    /// </summary>
    [Fact]
    public async Task RevokeAllForUserAsync_Should_DelegateToRepository()
    {
        // Arrange
        Mock<IRefreshTokenRepository> db = new();
        db.Setup(dataStore => dataStore.RevokeAllRefreshTokensForUserAsync(new UserId(44), It.IsAny<CancellationToken>())).Returns(ValueTask.CompletedTask);

        AuthTokenService sut = CreateSut(db, new Mock<IJwtTokenProvider>());

        // Act
        Result result = await sut.RevokeAllForUserAsync(new UserId(44));

        // Assert
        Assert.True(result.IsSuccess);
        db.Verify(dataStore => dataStore.RevokeAllRefreshTokensForUserAsync(new UserId(44), It.IsAny<CancellationToken>()), Times.Once);
    }

    /// <summary>
    /// Tests that <see cref="AuthTokenService.RotateAsync"/> rejects rotation when the token's absolute session lifetime has expired.
    /// </summary>
    [Fact]
    public async Task RotateAsync_Should_Fail_WhenAbsoluteSessionLifetimeExpired()
    {
        // Arrange
        DateTime nowUtc = new(2026, 8, 16, 12, 0, 0, DateTimeKind.Utc);
        FakeTimeProvider timeProvider = new(new DateTimeOffset(nowUtc));

        string plain = "active-token";
        string hash = RefreshTokenHashUtility.Hash(plain);
        User user = new() { Id = new UserId(1), Email = Email.Parse("user@test.com"), Name = "User" };

        // Sliding ExpiresAt is in the future, but AbsoluteExpiresAt is in the past
        RefreshToken old = RefreshToken.Create(
            user.Id,
            hash,
            expiresAt: nowUtc.AddDays(5),
            createdAt: nowUtc.AddDays(-35),
            absoluteExpiresAt: nowUtc.AddDays(-1));
        typeof(RefreshToken).GetProperty(nameof(RefreshToken.User))!.SetValue(old, user);

        Mock<IRefreshTokenRepository> db = new();
        db.Setup(repo => repo.GetRefreshTokenByHashAsync(hash, It.IsAny<CancellationToken>()))
            .ReturnsAsync(old);

        AuthTokenService sut = CreateSut(db, new Mock<IJwtTokenProvider>(), timeProvider: timeProvider);

        // Act
        Result<AuthTokensResultDto> result = await sut.RotateAsync(plain);

        // Assert
        Assert.True(result.IsFailed);
        Assert.IsType<InvalidCredentialsError>(result.Errors[0]);
    }

    /// <summary>
    /// Tests that <see cref="AuthTokenService.RotateAsync"/> caps the new token's ExpiresAt timestamp so it never exceeds AbsoluteExpiresAt.
    /// </summary>
    [Fact]
    public async Task RotateAsync_Should_CapNewExpiresAt_ToAbsoluteExpiresAt()
    {
        // Arrange
        DateTime nowUtc = new(2026, 8, 16, 12, 0, 0, DateTimeKind.Utc);
        FakeTimeProvider timeProvider = new(new DateTimeOffset(nowUtc));

        string plain = "active-token";
        string hash = RefreshTokenHashUtility.Hash(plain);
        User user = new() { Id = new UserId(1), Email = Email.Parse("user@test.com"), Name = "User" };

        DateTime absoluteCap = nowUtc.AddDays(3); // Less than the 14-day sliding window
        RefreshToken old = RefreshToken.Create(
            user.Id,
            hash,
            expiresAt: nowUtc.AddDays(14),
            createdAt: nowUtc.AddDays(-27),
            absoluteExpiresAt: absoluteCap);
        typeof(RefreshToken).GetProperty(nameof(RefreshToken.User))!.SetValue(old, user);

        RefreshToken? capturedNew = null;
        Mock<IRefreshTokenRepository> db = new();
        db.Setup(repo => repo.GetRefreshTokenByHashAsync(hash, It.IsAny<CancellationToken>()))
            .ReturnsAsync(old);
        db.Setup(repo => repo.CompleteRefreshRotationAsync(It.IsAny<RefreshToken>(), It.IsAny<RefreshToken>(), It.IsAny<CancellationToken>()))
            .Callback<RefreshToken, RefreshToken, CancellationToken>((_, n, _) => capturedNew = n)
            .ReturnsAsync(true);

        Mock<IJwtTokenProvider> jwt = new();
        jwt.Setup(j => j.Issue(user.Id, user.Email.Value, user.Name))
            .Returns(new JwtAccessTokenResultDto("new-jwt", nowUtc.AddMinutes(15)));

        AuthTokenService sut = CreateSut(db, jwt, timeProvider: timeProvider);

        // Act
        Result<AuthTokensResultDto> result = await sut.RotateAsync(plain);

        // Assert
        Assert.True(result.IsSuccess);
        Assert.NotNull(capturedNew);
        Assert.Equal(absoluteCap, capturedNew!.ExpiresAt);
        Assert.Equal(absoluteCap, capturedNew.AbsoluteExpiresAt);
    }
}

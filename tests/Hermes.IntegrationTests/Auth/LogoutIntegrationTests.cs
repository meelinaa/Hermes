using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Hermes.IntegrationTests.Infrastructure;
using MySqlConnector;

namespace Hermes.IntegrationTests.Auth;

/// <summary>
/// Verifies which sessions a logout ends (H8, F3, L20), including the race with a token rotation in another tab.
/// </summary>
[Trait("Integration", "Docker")]
[Collection(nameof(HermesIntegrationCollection))]
public sealed class LogoutIntegrationTests(MySqlApiFixture fixture)
{
    private static readonly JsonSerializerOptions _jsonWeb = new(JsonSerializerDefaults.Web);

    /// <summary>Tokens of one signed-in device.</summary>
    private sealed record Session(string AccessToken, string RefreshToken);

    /// <summary>
    /// Tests that logging out with the refresh token ends only this session; other devices stay signed in.
    /// </summary>
    [Fact]
    public async Task Logout_with_refresh_token_keeps_other_devices_signed_in()
    {
        // Arrange
        using HttpClient client = fixture.Factory.CreateClient();
        (_, string email) = await AuthIntegrationFlows.RegisterUserAsync(client);
        Session thisDevice = await LoginAsync(client, email);
        Session otherDevice = await LoginAsync(client, email);

        // Act
        using HttpResponseMessage response = await LogoutAsync(client, thisDevice.AccessToken, thisDevice.RefreshToken);

        // Assert
        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        await AssertSessionAsync(client, thisDevice.RefreshToken, HttpStatusCode.Unauthorized);
        await AssertSessionAsync(client, otherDevice.RefreshToken, HttpStatusCode.OK);
    }

    /// <summary>
    /// Tests that logging out without a refresh token ends the sessions on all devices.
    /// </summary>
    [Fact]
    public async Task Logout_without_refresh_token_ends_sessions_on_all_devices()
    {
        // Arrange
        using HttpClient client = fixture.Factory.CreateClient();
        (_, string email) = await AuthIntegrationFlows.RegisterUserAsync(client);
        Session thisDevice = await LoginAsync(client, email);
        Session otherDevice = await LoginAsync(client, email);

        // Act
        using HttpResponseMessage response = await LogoutAsync(client, thisDevice.AccessToken, refreshToken: null);

        // Assert
        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        await AssertSessionAsync(client, thisDevice.RefreshToken, HttpStatusCode.Unauthorized);
        await AssertSessionAsync(client, otherDevice.RefreshToken, HttpStatusCode.Unauthorized);
    }

    /// <summary>
    /// Tests that a replaced token still ends its session (L20), for example if another tab refreshed it several times.
    /// Otherwise, the user would appear to be signed out, but the latest token would stay valid.
    /// </summary>
    [Fact]
    public async Task Logout_with_replaced_refresh_token_ends_the_current_session()
    {
        // Arrange
        using HttpClient client = fixture.Factory.CreateClient();
        (_, string email) = await AuthIntegrationFlows.RegisterUserAsync(client);
        Session session = await LoginAsync(client, email);
        Session otherDevice = await LoginAsync(client, email);
        string second = await AuthIntegrationFlows.RefreshAndGetNewRefreshAsync(client, session.RefreshToken);
        string latest = await AuthIntegrationFlows.RefreshAndGetNewRefreshAsync(client, second);

        // Act
        using HttpResponseMessage response = await LogoutAsync(client, session.AccessToken, session.RefreshToken);

        // Assert
        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        await AssertSessionAsync(client, latest, HttpStatusCode.Unauthorized);
        await AssertSessionAsync(client, otherDevice.RefreshToken, HttpStatusCode.OK);
    }

    /// <summary>
    /// Tests that another user's token is rejected: neither that session nor the caller's own one ends.
    /// </summary>
    [Fact]
    public async Task Logout_with_token_of_another_user_ends_no_session()
    {
        // Arrange
        using HttpClient client = fixture.Factory.CreateClient();
        (_, string email) = await AuthIntegrationFlows.RegisterUserAsync(client);
        (_, string victimEmail) = await AuthIntegrationFlows.RegisterUserAsync(client);
        Session own = await LoginAsync(client, email);
        Session victim = await LoginAsync(client, victimEmail);

        // Act
        using HttpResponseMessage response = await LogoutAsync(client, own.AccessToken, victim.RefreshToken);

        // Assert
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        await AssertSessionAsync(client, victim.RefreshToken, HttpStatusCode.OK);
        await AssertSessionAsync(client, own.RefreshToken, HttpStatusCode.OK);
    }

    /// <summary>
    /// Tests the race with a rotation in another tab: the rotation has replaced the token but is not committed yet when the
    /// logout starts. The new token must not survive, regardless of whether one or all sessions end.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Logout_during_rotation_also_ends_the_new_token(bool allDevices)
    {
        // Arrange
        using HttpClient client = fixture.Factory.CreateClient();
        (_, string email) = await AuthIntegrationFlows.RegisterUserAsync(client);
        Session session = await LoginAsync(client, email);
        string newToken = Convert.ToBase64String(RandomNumberGenerator.GetBytes(64));

        await using MySqlConnection connection = new(fixture.ConnectionString);
        await connection.OpenAsync();
        await using MySqlTransaction rotation = await connection.BeginTransactionAsync();
        await RotateWithoutCommitAsync(connection, rotation, session.RefreshToken, newToken);

        // Act: the logout has to wait for the rotation
        Task<HttpResponseMessage> logout = LogoutAsync(client, session.AccessToken, allDevices ? null : session.RefreshToken);
        await Task.WhenAny(logout, Task.Delay(TimeSpan.FromSeconds(1)));
        Assert.False(logout.IsCompleted);
        await rotation.CommitAsync();
        using HttpResponseMessage response = await logout;

        // Assert
        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        await AssertSessionAsync(client, newToken, HttpStatusCode.Unauthorized);
    }

    /// <summary>
    /// Does the same as <c>RefreshTokenRepository.CompleteRefreshRotationAsync</c>, but leaves the transaction open.
    /// </summary>
    private static async Task RotateWithoutCommitAsync(MySqlConnection connection, MySqlTransaction transaction, string oldToken, string newToken)
    {
        await using MySqlCommand command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText =
            """
            INSERT INTO refresh_tokens (UserId, TokenHash, ExpiresAt, CreatedAt, AbsoluteExpiresAt)
            SELECT UserId, @newHash, ExpiresAt, UTC_TIMESTAMP(6), AbsoluteExpiresAt FROM refresh_tokens WHERE TokenHash = @oldHash;

            UPDATE refresh_tokens SET RevokedAt = UTC_TIMESTAMP(6), ReplacedByTokenId = LAST_INSERT_ID() WHERE TokenHash = @oldHash;
            """;
        command.Parameters.AddWithValue("@oldHash", Hash(oldToken));
        command.Parameters.AddWithValue("@newHash", Hash(newToken));
        Assert.Equal(2, await command.ExecuteNonQueryAsync());
    }

    private static string Hash(string token) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(token)));

    private static async Task<Session> LoginAsync(HttpClient client, string email)
    {
        using HttpResponseMessage response = await AuthIntegrationFlows.LoginResponseAsync(client, email, AuthIntegrationFlows.DEFAULT_PASSWORD);
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync<Session>(_jsonWeb)
            ?? throw new InvalidOperationException("Login response is empty.");
    }

    private static async Task<HttpResponseMessage> LogoutAsync(HttpClient client, string accessToken, string? refreshToken)
    {
        using HttpRequestMessage request = new(HttpMethod.Post, "/api/v1/auth/logout");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
        request.Content = JsonContent.Create(new { refreshToken }, options: _jsonWeb);
        return await client.SendAsync(request);
    }

    /// <summary>
    /// Checks whether a session is still active by refreshing it.
    /// </summary>
    private static async Task AssertSessionAsync(HttpClient client, string refreshToken, HttpStatusCode expectedStatusCode)
    {
        using HttpResponseMessage response = await AuthIntegrationFlows.RefreshResponseAsync(client, refreshToken);
        Assert.Equal(expectedStatusCode, response.StatusCode);
    }
}

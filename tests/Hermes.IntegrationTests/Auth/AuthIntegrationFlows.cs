using System;
using System.Collections.Generic;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Hermes.IntegrationTests.Infrastructure;

namespace Hermes.IntegrationTests.Auth;

public static class AuthIntegrationFlows
{
    public const string DEFAULT_PASSWORD = "Integration_Auth_Pwd_1!";
    private static readonly JsonSerializerOptions _jsonWeb = new(JsonSerializerDefaults.Web);

    public static async Task<(int UserId, string Email)> RegisterUserAsync(HttpClient client, string password = DEFAULT_PASSWORD)
    {
        string email = $"auth-{Guid.NewGuid():N}@integration.hermes";
        using HttpResponseMessage response = await RegisterResponseAsync(client, email, password);
        response.EnsureSuccessStatusCode();

        using JsonDocument json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        int userId = json.RootElement.GetProperty("userId").GetInt32();
        return (userId, email);
    }

    public static Task<HttpResponseMessage> RegisterResponseAsync(HttpClient client, string email, string password) =>
        client.PostAsJsonAsync("/api/v1/users", new { name = "Integration Auth User", email, password }, _jsonWeb);

    /// <summary>Registers a user with a verified email address, as required for active newsletter subscriptions.</summary>
    public static async Task<(int UserId, string Email)> RegisterVerifiedUserAsync(HttpClient client, MySqlApiFixture fixture)
    {
        (int userId, string email) = await RegisterUserAsync(client);
        await fixture.MarkEmailVerifiedAsync(userId);
        return (userId, email);
    }

    public static Task<HttpResponseMessage> LoginResponseAsync(HttpClient client, string email, string password) =>
        client.PostAsJsonAsync(
            "/api/v1/auth/login",
            new { email, password },
            _jsonWeb);

    public static async Task<string> LoginAndGetRefreshAsync(HttpClient client, string email, string password)
    {
        using HttpResponseMessage response = await LoginResponseAsync(client, email, password);
        response.EnsureSuccessStatusCode();
        using JsonDocument json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return json.RootElement.GetProperty("refreshToken").GetString()
            ?? throw new InvalidOperationException("Login response missing refreshToken.");
    }

    public static async Task<string> LoginAndGetAccessAsync(HttpClient client, string email, string password)
    {
        using HttpResponseMessage response = await LoginResponseAsync(client, email, password);
        response.EnsureSuccessStatusCode();
        using JsonDocument json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return json.RootElement.GetProperty("accessToken").GetString()
            ?? throw new InvalidOperationException("Login response missing accessToken.");
    }

    /// <summary>Deletes the account. This needs the password, because somebody else may be using the session.</summary>
    public static async Task<HttpResponseMessage> DeleteUserAsync(
        HttpClient client, int userId, string accessToken, string? password = DEFAULT_PASSWORD)
    {
        using HttpRequestMessage request = new(HttpMethod.Post, $"/api/v1/users/{userId}/deletions")
        {
            Content = JsonContent.Create(new { currentPassword = password }, options: _jsonWeb)
        };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
        return await client.SendAsync(request);
    }

    public static Task<HttpResponseMessage> RefreshResponseAsync(HttpClient client, string refreshToken) =>
        client.PostAsJsonAsync("/api/v1/auth/refresh", new { refreshToken }, _jsonWeb);

    public static async Task<string> RefreshAndGetNewRefreshAsync(HttpClient client, string refreshToken)
    {
        using HttpResponseMessage response = await RefreshResponseAsync(client, refreshToken);
        response.EnsureSuccessStatusCode();
        using JsonDocument json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return json.RootElement.GetProperty("refreshToken").GetString()
            ?? throw new InvalidOperationException("Refresh response missing refreshToken.");
    }
}

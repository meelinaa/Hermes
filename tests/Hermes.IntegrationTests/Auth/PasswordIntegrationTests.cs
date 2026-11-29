using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Hermes.IntegrationTests.Infrastructure;

namespace Hermes.IntegrationTests.Auth;

/// <summary>
/// Tests with the real API that passwords are always used exactly as entered (M5).
/// </summary>
[Trait("Integration", "Docker")]
[Collection(nameof(HermesIntegrationCollection))]
public sealed class PasswordIntegrationTests(MySqlApiFixture fixture)
{
    /// <summary>
    /// Tests that spaces at the start and end count when registering, signing in, and changing the password. Previously, they
    /// were only removed when changing it, so users could not change their password or locked themselves out.
    /// </summary>
    [Fact]
    public async Task Spaces_Should_BePartOfThePassword()
    {
        // Arrange
        const string OLD_PASSWORD = "  Old_Password_1#  ";
        const string NEW_PASSWORD = "  New_Password_2#  ";
        using HttpClient client = fixture.Factory.CreateClient();
        (int userId, string email) = await AuthIntegrationFlows.RegisterUserAsync(client, OLD_PASSWORD);
        string token = await AuthIntegrationFlows.LoginAndGetAccessAsync(client, email, OLD_PASSWORD);

        // Act
        HttpStatusCode trimmedCurrent = await ChangePasswordAsync(client, userId, email, token, OLD_PASSWORD.Trim(), NEW_PASSWORD);
        HttpStatusCode changed = await ChangePasswordAsync(client, userId, email, token, OLD_PASSWORD, NEW_PASSWORD);

        // Assert
        Assert.Equal((HttpStatusCode.BadRequest, HttpStatusCode.OK), (trimmedCurrent, changed));
        Assert.Equal(HttpStatusCode.OK, await LoginAsync(client, email, NEW_PASSWORD));
        Assert.Equal(HttpStatusCode.Unauthorized, await LoginAsync(client, email, NEW_PASSWORD.Trim()));
    }

    /// <summary>
    /// Tests that a new password must not consist of spaces or have more than 72 bytes. Spaces used to be ignored without a
    /// message. BCrypt ignores everything after 72 bytes, so any ending would work for signing in.
    /// </summary>
    [Fact]
    public async Task NewPassword_Should_BeRejected_When_SpacesOrTooLong()
    {
        // Arrange
        using HttpClient client = fixture.Factory.CreateClient();
        string maximum = new('x', 72);
        (int userId, string email) = await AuthIntegrationFlows.RegisterUserAsync(client, maximum);
        string token = await AuthIntegrationFlows.LoginAndGetAccessAsync(client, email, maximum);

        // Act
        HttpStatusCode spaces = await ChangePasswordAsync(client, userId, email, token, maximum, new string(' ', 10));
        HttpStatusCode tooLong = await ChangePasswordAsync(client, userId, email, token, maximum, maximum + "y");
        using HttpResponseMessage registration = await AuthIntegrationFlows.RegisterResponseAsync(
            client, $"too-long-{Guid.NewGuid():N}@integration.hermes", maximum + "y");

        // Assert
        Assert.Equal((HttpStatusCode.BadRequest, HttpStatusCode.BadRequest), (spaces, tooLong));
        Assert.Equal(HttpStatusCode.BadRequest, registration.StatusCode);
        Assert.Contains("72 bytes", await registration.Content.ReadAsStringAsync());
        Assert.Equal(HttpStatusCode.OK, await LoginAsync(client, email, maximum));
    }

    private static async Task<HttpStatusCode> ChangePasswordAsync(
        HttpClient client, int userId, string email, string token, string currentPassword, string newPassword)
    {
        using HttpRequestMessage request = new(HttpMethod.Put, $"/api/v1/users/{userId}")
        {
            Content = JsonContent.Create(new { id = userId, name = "Password Test", email, currentPassword, newPassword }),
        };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        using HttpResponseMessage response = await client.SendAsync(request);
        return response.StatusCode;
    }

    private static async Task<HttpStatusCode> LoginAsync(HttpClient client, string email, string password)
    {
        using HttpResponseMessage response = await AuthIntegrationFlows.LoginResponseAsync(client, email, password);
        return response.StatusCode;
    }
}

using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Hermes.Api.Constants;
using Hermes.Application.Ports.Outbound.Persistence;
using Hermes.Domain.ValueObjects;
using Hermes.IntegrationTests.Auth;
using Hermes.IntegrationTests.Infrastructure;
using Microsoft.Extensions.DependencyInjection;

namespace Hermes.IntegrationTests.Users;

/// <summary>
/// Verifies that important changes to an account need the password, because somebody else may be using the session, e.g. at
/// an unlocked computer.
/// </summary>
[Trait("Integration", "Docker")]
[Collection(nameof(HermesIntegrationCollection))]
public sealed class PasswordConfirmationIntegrationTests(MySqlApiFixture fixture) : IAsyncLifetime
{
    private const string WRONG_PASSWORD = "Wrong_Password_1!";

    private readonly HttpClient _client = fixture.Factory.CreateClient();
    private int _userId;
    private string _email = null!;
    private string _accessToken = null!;

    public async Task InitializeAsync()
    {
        (_userId, _email) = await AuthIntegrationFlows.RegisterUserAsync(_client);
        _accessToken = await AuthIntegrationFlows.LoginAndGetAccessAsync(_client, _email, AuthIntegrationFlows.DEFAULT_PASSWORD);
    }

    public Task DisposeAsync()
    {
        _client.Dispose();
        return Task.CompletedTask;
    }

    /// <summary>
    /// Tests that the email address can only be changed with the password (M27). It is needed to sign in, so somebody else
    /// could otherwise lock the user out.
    /// </summary>
    [Theory]
    [InlineData(null, HttpStatusCode.BadRequest)]
    [InlineData(WRONG_PASSWORD, HttpStatusCode.BadRequest)]
    [InlineData(AuthIntegrationFlows.DEFAULT_PASSWORD, HttpStatusCode.OK)]
    public async Task Email_can_only_be_changed_with_the_password(string? password, HttpStatusCode expectedStatus)
    {
        // Act
        using HttpResponseMessage response = await UpdateAsync("Erika", $"new-{Guid.NewGuid():N}@integration.hermes", password);

        // Assert
        Assert.Equal(expectedStatus, response.StatusCode);
        Assert.Equal(password == WRONG_PASSWORD, await IsWrongPasswordProblemAsync(response));
        Assert.Equal(!response.IsSuccessStatusCode, await CanSignInAsync());
    }

    /// <summary>
    /// Tests that other changes do not need the password. The same address in capital letters is not a different one. Other
    /// users keep their names.
    /// </summary>
    [Fact]
    public async Task Name_can_be_changed_without_the_password()
    {
        // Arrange
        (int otherUserId, _) = await AuthIntegrationFlows.RegisterUserAsync(_client);

        // Act
        using HttpResponseMessage response = await UpdateAsync("New Name", _email.ToUpperInvariant(), password: null);
        JsonElement user = await response.Content.ReadFromJsonAsync<JsonElement>();

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(("New Name", _email), (user.GetProperty("name").GetString(), user.GetProperty("email").GetString()));
        using IServiceScope scope = fixture.Factory.Services.CreateScope();
        IUserStore users = scope.ServiceProvider.GetRequiredService<IUserStore>();
        Assert.NotEqual("New Name", (await users.GetUserByIdAsync(new UserId(otherUserId)))!.Name);
    }

    /// <summary>
    /// Tests that the account can only be deleted with the password (F12).
    /// </summary>
    [Theory]
    [InlineData(null, HttpStatusCode.BadRequest)]
    [InlineData("", HttpStatusCode.BadRequest)]
    [InlineData(WRONG_PASSWORD, HttpStatusCode.BadRequest)]
    [InlineData(AuthIntegrationFlows.DEFAULT_PASSWORD, HttpStatusCode.NoContent)]
    public async Task Account_can_only_be_deleted_with_the_password(string? password, HttpStatusCode expectedStatus)
    {
        // Act
        using HttpResponseMessage response = await AuthIntegrationFlows.DeleteUserAsync(_client, _userId, _accessToken, password);

        // Assert
        Assert.Equal(expectedStatus, response.StatusCode);
        Assert.Equal(password == WRONG_PASSWORD, await IsWrongPasswordProblemAsync(response));
        Assert.Equal(!response.IsSuccessStatusCode, await CanSignInAsync());
    }

    /// <summary>
    /// Tests that the previous request, which did not need the password, no longer works.
    /// </summary>
    [Fact]
    public async Task Account_cannot_be_deleted_with_the_previous_request()
    {
        // Act
        using HttpResponseMessage response = await SendAsync(HttpMethod.Delete, body: null);

        // Assert
        Assert.Equal(HttpStatusCode.MethodNotAllowed, response.StatusCode);
        Assert.True(await CanSignInAsync());
    }

    private Task<HttpResponseMessage> UpdateAsync(string name, string email, string? password) =>
        SendAsync(HttpMethod.Put, new { id = _userId, name, email, currentPassword = password });

    private async Task<HttpResponseMessage> SendAsync(HttpMethod method, object? body)
    {
        using HttpRequestMessage request = new(method, $"/api/v1/users/{_userId}");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _accessToken);
        request.Content = body is null ? null : JsonContent.Create(body);
        return await _client.SendAsync(request);
    }

    /// <summary>The app uses the type of the problem to show a suitable message.</summary>
    private static async Task<bool> IsWrongPasswordProblemAsync(HttpResponseMessage response) =>
        (await response.Content.ReadAsStringAsync()).Contains(HermesProblemTypeConstants.WRONG_CURRENT_PASSWORD, StringComparison.Ordinal);

    private async Task<bool> CanSignInAsync()
    {
        using HttpResponseMessage response = await AuthIntegrationFlows.LoginResponseAsync(_client, _email, AuthIntegrationFlows.DEFAULT_PASSWORD);
        return response.IsSuccessStatusCode;
    }
}

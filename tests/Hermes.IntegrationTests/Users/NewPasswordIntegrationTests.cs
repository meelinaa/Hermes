using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Hermes.Api;
using Hermes.Application.Ports.Outbound.Persistence;
using Hermes.Application.Ports.Outbound.Security;
using Hermes.Domain.Entities;
using Hermes.Domain.ValueObjects;
using Hermes.Infrastructure.Adapters.Outbound.Security;
using Hermes.IntegrationTests.Auth;
using Hermes.IntegrationTests.Infrastructure;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;

namespace Hermes.IntegrationTests.Users;

/// <summary>
/// Tests with the real API that the old password allows nothing any more as soon as there is a new one (M30), not even in
/// requests that have already checked it. Users set a new password when somebody else knows the old one. This API uses a
/// higher work factor for new hashes, so signing in for the first time replaces the hash.
/// </summary>
[Trait("Integration", "Docker")]
[Collection(nameof(HermesIntegrationCollection))]
public sealed class NewPasswordIntegrationTests : IAsyncLifetime
{
    private const string OLD_PASSWORD = AuthIntegrationFlows.DEFAULT_PASSWORD;
    private const string NEW_PASSWORD = "New_Password_2#";

    private readonly HookedPasswordHasher _hasher = new();
    private readonly MySqlApiFixture _fixture;
    private readonly WebApplicationFactory<ApiWebApplicationMarker> _api;
    private readonly HttpClient _client;
    private int _userId;
    private string _email = null!;
    private string _accessToken = null!;

    public NewPasswordIntegrationTests(MySqlApiFixture fixture)
    {
        _fixture = fixture;
        _api = fixture.Factory.WithWebHostBuilder(builder =>
            builder.ConfigureTestServices(services => services.AddSingleton<IPasswordHasher>(_hasher)));
        _client = _api.CreateClient();
    }

    public async Task InitializeAsync()
    {
        using HttpClient client = _fixture.Factory.CreateClient();
        (_userId, _email) = await AuthIntegrationFlows.RegisterUserAsync(client);
        _accessToken = await AuthIntegrationFlows.LoginAndGetAccessAsync(client, _email, OLD_PASSWORD);
    }

    public async Task DisposeAsync()
    {
        _client.Dispose();
        await _api.DisposeAsync();
    }

    /// <summary>
    /// Tests that all sessions end, even if they have already been renewed. New ones can be renewed several times.
    /// </summary>
    [Fact]
    public async Task New_password_ends_all_sessions()
    {
        // Arrange
        string first = await LoginAsync(OLD_PASSWORD);
        string second = await AuthIntegrationFlows.RefreshAndGetNewRefreshAsync(_client, await LoginAsync(OLD_PASSWORD));

        // Act
        HttpStatusCode change = await UpdateAsync(_email, NEW_PASSWORD);

        // Assert
        Assert.Equal(
            (HttpStatusCode.OK, HttpStatusCode.Unauthorized, HttpStatusCode.Unauthorized),
            (change, await RefreshAsync(first), await RefreshAsync(second)));
        string renewed = await AuthIntegrationFlows.RefreshAndGetNewRefreshAsync(_client, await LoginAsync(NEW_PASSWORD));
        Assert.Equal(HttpStatusCode.OK, await RefreshAsync(renewed));
    }

    /// <summary>
    /// Tests that signing in replaces an older hash. This is not a new password, so all sessions stay valid.
    /// </summary>
    [Fact]
    public async Task Older_hash_is_replaced_when_signing_in()
    {
        // Arrange
        using HttpClient client = _fixture.Factory.CreateClient();
        string session = await AuthIntegrationFlows.LoginAndGetRefreshAsync(client, _email, OLD_PASSWORD);
        string before = await GetPasswordHashAsync();

        // Act
        await LoginAsync(OLD_PASSWORD);
        string after = await GetPasswordHashAsync();
        await LoginAsync(OLD_PASSWORD);

        // Assert: the second time, nothing changes
        Assert.StartsWith("$2a$04$", before);
        Assert.StartsWith("$2a$05$", after);
        Assert.Equal(after, await GetPasswordHashAsync());
        Assert.Equal(HttpStatusCode.OK, await RefreshAsync(session));
    }

    /// <summary>
    /// Tests that a session cannot be renewed if it was started with the old password at the same time. Replacing the older
    /// hash must not overwrite the new one, either.
    /// </summary>
    [Fact]
    public async Task New_password_also_ends_sessions_that_are_just_being_started()
    {
        // Arrange
        HttpStatusCode? change = null;
        _hasher.AfterNextCheck = async () => change = await UpdateAsync(_email, NEW_PASSWORD);

        // Act
        string refreshToken = await LoginAsync(OLD_PASSWORD);

        // Assert
        Assert.Equal((HttpStatusCode.OK, HttpStatusCode.Unauthorized), (change, await RefreshAsync(refreshToken)));
        await LoginAsync(NEW_PASSWORD);
    }

    /// <summary>
    /// Tests that a new password is kept if the address or the password is changed with the old one at the same time.
    /// Previously, the old password was valid again after changing the address.
    /// </summary>
    [Theory]
    [InlineData(null)]
    [InlineData("Other_Password_3#")]
    public async Task New_password_is_kept(string? otherPassword)
    {
        // Arrange
        HttpStatusCode? change = null;
        _hasher.AfterNextCheck = async () => change = await UpdateAsync(_email, NEW_PASSWORD);

        // Act
        HttpStatusCode other = await UpdateAsync(otherPassword is null ? CreateEmail() : _email, otherPassword);

        // Assert
        Assert.Equal((HttpStatusCode.OK, HttpStatusCode.BadRequest), (change, other));
        await LoginAsync(NEW_PASSWORD);
    }

    [Fact]
    public async Task Account_cannot_be_deleted_with_the_old_password()
    {
        // Arrange
        HttpStatusCode? change = null;
        _hasher.AfterNextCheck = async () => change = await UpdateAsync(_email, NEW_PASSWORD);

        // Act
        using HttpResponseMessage deletion = await AuthIntegrationFlows.DeleteUserAsync(
            _client, _userId, _accessToken, OLD_PASSWORD);

        // Assert
        Assert.Equal((HttpStatusCode.OK, HttpStatusCode.BadRequest), (change, deletion.StatusCode));
        await LoginAsync(NEW_PASSWORD);
    }

    /// <summary>
    /// Tests that nothing is saved if there is a new password since the user was loaded. After loading the user again, only
    /// changed values are saved, so a name that was changed at the same time is kept.
    /// </summary>
    [Fact]
    public async Task User_can_be_changed_after_loading_it_again()
    {
        // Arrange
        UserId id = new(_userId);
        Email newEmail = Email.Parse(CreateEmail());
        using IServiceScope scope = _api.Services.CreateScope();
        using IServiceScope otherScope = _api.Services.CreateScope();
        IUserStore users = scope.ServiceProvider.GetRequiredService<IUserStore>();
        User outdated = (await users.GetUserForUpdateAsync(id))!;
        Assert.Equal(HttpStatusCode.OK, await UpdateAsync(_email, NEW_PASSWORD));

        // Act
        outdated.ChangePrimaryEmail(newEmail);
        bool outdatedSaved = await users.TryUpdateUserAsync(outdated);
        string emailAfterConflict = (await users.GetUserByIdAsync(id))!.Email;

        User current = (await users.GetUserForUpdateAsync(id))!;
        await otherScope.ServiceProvider.GetRequiredService<IUserStore>().RenameUserAsync(id, "Erika");
        current.ChangePrimaryEmail(newEmail);
        bool currentSaved = await users.TryUpdateUserAsync(current);

        // Assert
        Assert.Equal((false, _email, true), (outdatedSaved, emailAfterConflict, currentSaved));
        Assert.Equal("Erika", (await users.GetUserByIdAsync(id))!.Name);
        _email = newEmail.Value;
        await LoginAsync(NEW_PASSWORD);
    }

    private static string CreateEmail() => $"new-{Guid.NewGuid():N}@integration.hermes";

    private async Task<HttpStatusCode> UpdateAsync(string email, string? newPassword)
    {
        using HttpRequestMessage request = new(HttpMethod.Put, $"/api/v1/users/{_userId}");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _accessToken);
        request.Content = JsonContent.Create(new { id = _userId, name = "Test", email, newPassword, currentPassword = OLD_PASSWORD });
        using HttpResponseMessage response = await _client.SendAsync(request);
        return response.StatusCode;
    }

    /// <summary>Signs in, or fails if the password is wrong.</summary>
    /// <returns>The refresh token.</returns>
    private Task<string> LoginAsync(string password) =>
        AuthIntegrationFlows.LoginAndGetRefreshAsync(_client, _email, password);

    private async Task<string> GetPasswordHashAsync()
    {
        using IServiceScope scope = _api.Services.CreateScope();
        User? user = await scope.ServiceProvider.GetRequiredService<IUserStore>().GetUserEntityByIdAsync(new UserId(_userId));
        return user!.PasswordHash;
    }

    private async Task<HttpStatusCode> RefreshAsync(string refreshToken)
    {
        using HttpResponseMessage response = await AuthIntegrationFlows.RefreshResponseAsync(_client, refreshToken);
        return response.StatusCode;
    }

    /// <summary>Uses BCrypt and can send another request while a password is being checked.</summary>
    private sealed class HookedPasswordHasher : IPasswordHasher
    {
        private readonly BCryptPasswordHasher _bcrypt = new(HermesApiWebApplicationFactory.WORK_FACTOR + 1);
        private Func<Task>? _afterNextCheck;

        public Func<Task> AfterNextCheck { set => _afterNextCheck = value; }

        public string HashPassword(string password) => _bcrypt.HashPassword(password);

        public bool VerifyPassword(string password, string passwordHash)
        {
            bool isCorrect = _bcrypt.VerifyPassword(password, passwordHash);
            if (Interlocked.Exchange(ref _afterNextCheck, null) is { } action)
                Task.Run(action).WaitAsync(TimeSpan.FromSeconds(30)).GetAwaiter().GetResult();

            return isCorrect;
        }

        public bool NeedsRehash(string passwordHash) => _bcrypt.NeedsRehash(passwordHash);
    }
}

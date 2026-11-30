using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json;
using Hermes.Application.Ports.Outbound.Persistence;
using Hermes.Application.Ports.Outbound.Security;
using Hermes.Domain.Entities;
using Hermes.Domain.ValueObjects;
using Hermes.Infrastructure.Adapters.Outbound.Persistence.Data;
using Hermes.IntegrationTests.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Hermes.IntegrationTests.Users;

[Trait("Integration", "Docker")]
[Collection(nameof(HermesIntegrationCollection))]
public sealed class UsersEmailVerificationIntegrationTests(MySqlApiFixture fixture)
{
    private static readonly JsonSerializerOptions _jsonWeb = new(JsonSerializerDefaults.Web);

    private static Task SeedVerificationChallengeAsync(
        HermesApiWebApplicationFactory factory,
        int userId,
        string code,
        DateTime expiryUtc) =>
        StoreChallengeAsync(
            factory, userId, factory.Services.GetRequiredService<IVerificationCodeHasher>().Hash(new UserId(userId), code), expiryUtc);

    private static async Task StoreChallengeAsync(
        HermesApiWebApplicationFactory factory,
        int userId,
        string storedCode,
        DateTime expiryUtc)
    {
        using IServiceScope scope = factory.Services.CreateScope();
        HermesDbContext db = scope.ServiceProvider.GetRequiredService<HermesDbContext>();
        User user = await db.Users.FirstAsync(userEntity => userEntity.Id == new Hermes.Domain.ValueObjects.UserId(userId));
        user.TwoFactorCode = storedCode;
        user.TwoFactorExpiry = expiryUtc;
        await db.SaveChangesAsync();
    }

    private static HttpRequestMessage AuthorizedGet(string relativeUri, string accessToken)
    {
        HttpRequestMessage request = new(HttpMethod.Get, relativeUri);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
        return request;
    }

    private static HttpRequestMessage AuthorizedPost(string relativeUri, string accessToken)
    {
        HttpRequestMessage request = new(HttpMethod.Post, relativeUri);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
        return request;
    }

    [Fact]
    public async Task Post_verify_with_own_userid_returns_Accepted()
    {
        using HttpClient client = fixture.Factory.CreateClient();
        (int userId, string email) = await AuthIntegrationFlows.RegisterUserAsync(client);
        string access = await AuthIntegrationFlows.LoginAndGetAccessAsync(client, email, AuthIntegrationFlows.DEFAULT_PASSWORD);

        string path = $"/api/v1/users/{userId}/email-verifications";
        using HttpResponseMessage response = await client.SendAsync(AuthorizedPost(path, access));

        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        using JsonDocument json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal(userId, json.RootElement.GetProperty("userId").GetInt32());
        Assert.Equal(email, json.RootElement.GetProperty("email").GetString());
    }

    /// <summary>
    /// Tests that users do not get a code for an address that is already verified (L21). It used to be sent anyway.
    /// </summary>
    [Fact]
    public async Task Post_verify_with_verified_email_returns_Conflict()
    {
        using HttpClient client = fixture.Factory.CreateClient();
        (int userId, string email) = await AuthIntegrationFlows.RegisterVerifiedUserAsync(client, fixture);
        string access = await AuthIntegrationFlows.LoginAndGetAccessAsync(client, email, AuthIntegrationFlows.DEFAULT_PASSWORD);

        using HttpResponseMessage response = await client.SendAsync(AuthorizedPost($"/api/v1/users/{userId}/email-verifications", access));

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        using JsonDocument json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal("https://hermes.dev/problems/email-already-verified", json.RootElement.GetProperty("type").GetString());
    }

    /// <summary>
    /// Tests that codes are only valid if they were hashed with the secret key (L21). There are only 1,000,000 codes, so
    /// without the key, anybody who can read the database could find out the code. Codes used to be accepted even if they
    /// were not hashed at all.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Post_verify_code_stored_without_the_secret_key_returns_BadRequest(bool isHashed)
    {
        // Arrange
        using HttpClient client = fixture.Factory.CreateClient();
        (int userId, string email) = await AuthIntegrationFlows.RegisterUserAsync(client);
        string access = await AuthIntegrationFlows.LoginAndGetAccessAsync(client, email, AuthIntegrationFlows.DEFAULT_PASSWORD);
        string stored = isHashed ? Convert.ToHexString(SHA256.HashData("654321"u8)) : "654321";
        await StoreChallengeAsync(fixture.Factory, userId, stored, DateTime.UtcNow.AddMinutes(10));

        // Act
        using HttpRequestMessage post = new(HttpMethod.Post, $"/api/v1/users/{userId}/email-verifications/confirmations");
        post.Headers.Authorization = new AuthenticationHeaderValue("Bearer", access);
        post.Content = JsonContent.Create(new { userId, code = 654321 }, options: _jsonWeb);
        using HttpResponseMessage response = await client.SendAsync(post);

        // Assert
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.False((await LoadUserAsync(userId)).IsEmailVerified);
    }

    [Fact]
    public async Task Post_verify_with_unknown_userid_returns_Forbidden()
    {
        using HttpClient client = fixture.Factory.CreateClient();
        (_, string email) = await AuthIntegrationFlows.RegisterUserAsync(client);
        string access = await AuthIntegrationFlows.LoginAndGetAccessAsync(client, email, AuthIntegrationFlows.DEFAULT_PASSWORD);

        int unknownUserId = int.MaxValue;
        string path = $"/api/v1/users/{unknownUserId}/email-verifications";
        using HttpResponseMessage response = await client.SendAsync(AuthorizedPost(path, access));

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task Post_verify_code_with_matching_challenge_returns_OK_and_sets_verified()
    {
        using HttpClient client = fixture.Factory.CreateClient();
        (int userId, string email) = await AuthIntegrationFlows.RegisterUserAsync(client);
        string access = await AuthIntegrationFlows.LoginAndGetAccessAsync(client, email, AuthIntegrationFlows.DEFAULT_PASSWORD);

        await SeedVerificationChallengeAsync(fixture.Factory, userId, "654321", DateTime.UtcNow.AddMinutes(10));

        using HttpRequestMessage post = new(HttpMethod.Post, $"/api/v1/users/{userId}/email-verifications/confirmations");
        post.Headers.Authorization = new AuthenticationHeaderValue("Bearer", access);
        post.Content = JsonContent.Create(new { userId, code = 654321 }, options: _jsonWeb);

        using HttpResponseMessage response = await client.SendAsync(post);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using (JsonDocument verified = JsonDocument.Parse(await response.Content.ReadAsStringAsync()))
        {
            Assert.True(verified.RootElement.GetProperty("isEmailVerified").GetBoolean());
            Assert.Equal(userId, verified.RootElement.GetProperty("userId").GetInt32());
        }

        using HttpResponseMessage profile = await client.SendAsync(AuthorizedGet($"/api/v1/users/{userId}", access));
        profile.EnsureSuccessStatusCode();
        using JsonDocument json = JsonDocument.Parse(await profile.Content.ReadAsStringAsync());
        Assert.True(json.RootElement.GetProperty("isEmailVerified").GetBoolean());
    }

    [Fact]
    public async Task Post_verify_code_wrong_digits_returns_BadRequest()
    {
        using HttpClient client = fixture.Factory.CreateClient();
        (int userId, string email) = await AuthIntegrationFlows.RegisterUserAsync(client);
        string access = await AuthIntegrationFlows.LoginAndGetAccessAsync(client, email, AuthIntegrationFlows.DEFAULT_PASSWORD);

        await SeedVerificationChallengeAsync(fixture.Factory, userId, "111111", DateTime.UtcNow.AddMinutes(10));

        using HttpRequestMessage post = new(HttpMethod.Post, $"/api/v1/users/{userId}/email-verifications/confirmations");
        post.Headers.Authorization = new AuthenticationHeaderValue("Bearer", access);
        post.Content = JsonContent.Create(new { userId, code = 999999 }, options: _jsonWeb);

        using HttpResponseMessage response = await client.SendAsync(post);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Post_verify_code_after_expiry_returns_BadRequest()
    {
        using HttpClient client = fixture.Factory.CreateClient();
        (int userId, string email) = await AuthIntegrationFlows.RegisterUserAsync(client);
        string access = await AuthIntegrationFlows.LoginAndGetAccessAsync(client, email, AuthIntegrationFlows.DEFAULT_PASSWORD);

        await SeedVerificationChallengeAsync(fixture.Factory, userId, "222222", DateTime.UtcNow.AddMinutes(-2));

        using HttpRequestMessage post = new(HttpMethod.Post, $"/api/v1/users/{userId}/email-verifications/confirmations");
        post.Headers.Authorization = new AuthenticationHeaderValue("Bearer", access);
        post.Content = JsonContent.Create(new { userId, code = 222222 }, options: _jsonWeb);

        using HttpResponseMessage response = await client.SendAsync(post);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    /// <summary>
    /// Tests the brute-force protection of the six-digit code (H4): a burst of parallel wrong guesses consumes at most
    /// <see cref="User.MAX_VERIFICATION_ATTEMPTS"/> attempts, after which even the correct code is rejected.
    /// </summary>
    [Fact]
    public async Task Post_verify_code_is_locked_after_max_attempts_even_for_parallel_guesses()
    {
        using HttpClient client = fixture.Factory.CreateClient();
        (int userId, string email) = await AuthIntegrationFlows.RegisterUserAsync(client);
        string access = await AuthIntegrationFlows.LoginAndGetAccessAsync(client, email, AuthIntegrationFlows.DEFAULT_PASSWORD);

        await SeedVerificationChallengeAsync(fixture.Factory, userId, "654321", DateTime.UtcNow.AddMinutes(10));

        Task<HttpResponseMessage> Guess(int code)
        {
            HttpRequestMessage post = new(HttpMethod.Post, $"/api/v1/users/{userId}/email-verifications/confirmations");
            post.Headers.Authorization = new AuthenticationHeaderValue("Bearer", access);
            post.Content = JsonContent.Create(new { userId, code }, options: _jsonWeb);
            return client.SendAsync(post);
        }

        HttpResponseMessage[] wrongGuesses = await Task.WhenAll(Enumerable.Range(100000, 12).Select(Guess));
        Assert.All(wrongGuesses, r => Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode));

        using HttpResponseMessage correct = await Guess(654321);
        Assert.Equal(HttpStatusCode.BadRequest, correct.StatusCode);
        Assert.Contains("Too many failed attempts", await correct.Content.ReadAsStringAsync());

        using IServiceScope scope = fixture.Factory.Services.CreateScope();
        HermesDbContext db = scope.ServiceProvider.GetRequiredService<HermesDbContext>();
        User stored = await db.Users.AsNoTracking().FirstAsync(u => u.Id == new Hermes.Domain.ValueObjects.UserId(userId));
        Assert.Equal(User.MAX_VERIFICATION_ATTEMPTS, stored.VerificationFailedAttempts);
        Assert.False(stored.IsEmailVerified);
    }

    /// <summary>
    /// Tests that a code sent to the old address cannot confirm a new one (M4). Otherwise an attacker could request a code
    /// for their own address, switch to a foreign one, confirm it, and send newsletters there.
    /// </summary>
    [Fact]
    public async Task Update_email_old_code_cannot_verify_new_address()
    {
        // Arrange
        using HttpClient client = fixture.Factory.CreateClient();
        (int userId, string email) = await AuthIntegrationFlows.RegisterUserAsync(client);
        string access = await AuthIntegrationFlows.LoginAndGetAccessAsync(client, email, AuthIntegrationFlows.DEFAULT_PASSWORD);
        await SeedVerificationChallengeAsync(fixture.Factory, userId, "654321", DateTime.UtcNow.AddMinutes(10));

        // Act
        using HttpRequestMessage changeEmail = new(HttpMethod.Put, $"/api/v1/users/{userId}");
        changeEmail.Headers.Authorization = new AuthenticationHeaderValue("Bearer", access);
        changeEmail.Content = JsonContent.Create(
            new
            {
                id = userId,
                name = "Integration Auth User",
                email = $"victim-{Guid.NewGuid():N}@integration.hermes",
                currentPassword = AuthIntegrationFlows.DEFAULT_PASSWORD
            },
            options: _jsonWeb);
        using HttpResponseMessage changed = await client.SendAsync(changeEmail);
        changed.EnsureSuccessStatusCode();

        using HttpRequestMessage confirm = new(HttpMethod.Post, $"/api/v1/users/{userId}/email-verifications/confirmations");
        confirm.Headers.Authorization = new AuthenticationHeaderValue("Bearer", access);
        confirm.Content = JsonContent.Create(new { userId, code = 654321 }, options: _jsonWeb);
        using HttpResponseMessage confirmed = await client.SendAsync(confirm);

        // Assert
        Assert.Equal(HttpStatusCode.BadRequest, confirmed.StatusCode);
        Assert.False((await LoadUserAsync(userId)).IsEmailVerified);
    }

    /// <summary>
    /// Tests the race "confirm the code and change the address at the same time" (M4): the address change loads the user
    /// as unverified, then the old address is verified in parallel, then the new address is saved.
    /// The new address must end up unverified although the loaded value already was "unverified".
    /// </summary>
    [Fact]
    public async Task Email_change_based_on_stale_data_leaves_new_address_unverified()
    {
        // Arrange
        using HttpClient client = fixture.Factory.CreateClient();
        (int id, _) = await AuthIntegrationFlows.RegisterUserAsync(client);
        UserId userId = new(id);
        Email newEmail = Email.Parse($"new-{Guid.NewGuid():N}@integration.hermes");

        using IServiceScope changeScope = fixture.Factory.Services.CreateScope();
        HermesDbContext changeDb = changeScope.ServiceProvider.GetRequiredService<HermesDbContext>();
        User loadedBeforeVerification = await changeDb.Users.FirstAsync(u => u.Id == userId);
        Assert.False(loadedBeforeVerification.IsEmailVerified);

        await StoreChallengeAsync(fixture.Factory, id, "stored", DateTime.UtcNow.AddMinutes(10));
        Assert.True(await UseVerificationStoreAsync(store => store.TryCompleteUserEmailVerificationAsync(userId, "stored")));
        Assert.True((await LoadUserAsync(id)).IsEmailVerified);

        // Act (the repository reuses the user that this scope loaded earlier)
        User update = await LoadUserAsync(id);
        update.ChangePrimaryEmail(newEmail);
        await changeScope.ServiceProvider.GetRequiredService<IUserRepository>().UpdateUserAsync(update);

        // Assert
        User stored = await LoadUserAsync(id);
        Assert.Equal(newEmail, stored.Email);
        Assert.False(stored.IsEmailVerified);
    }

    /// <summary>
    /// Tests the reverse order of the same race (M4): once the address has changed, confirming the previously checked code fails.
    /// </summary>
    [Fact]
    public async Task Checked_code_cannot_complete_verification_after_email_change()
    {
        // Arrange
        using HttpClient client = fixture.Factory.CreateClient();
        (int id, _) = await AuthIntegrationFlows.RegisterUserAsync(client);
        await StoreChallengeAsync(fixture.Factory, id, "stored", DateTime.UtcNow.AddMinutes(10));
        await ChangeEmailAsync(id, Email.Parse($"new-{Guid.NewGuid():N}@integration.hermes"));

        // Act
        bool completed = await UseVerificationStoreAsync(store => store.TryCompleteUserEmailVerificationAsync(new UserId(id), "stored"));

        // Assert
        Assert.False(completed);
        Assert.False((await LoadUserAsync(id)).IsEmailVerified);
    }

    /// <summary>
    /// Tests that the worker cannot store a code for an address the user no longer has (M4). The comparison must be exact:
    /// the default collation treats "ss" and "ß" as equal, although they are different mailboxes.
    /// </summary>
    [Theory]
    [InlineData("mail", "other")]
    [InlineData("strasse", "straße")]
    public async Task Code_for_old_address_is_not_stored_after_email_change(string oldLocalPart, string newLocalPart)
    {
        // Arrange
        using HttpClient client = fixture.Factory.CreateClient();
        (int id, _) = await AuthIntegrationFlows.RegisterUserAsync(client);
        string domain = $"{Guid.NewGuid():N}.hermes";
        Email oldEmail = Email.Parse($"{oldLocalPart}@{domain}");
        Email newEmail = Email.Parse($"{newLocalPart}@{domain}");
        await ChangeEmailAsync(id, oldEmail);
        await ChangeEmailAsync(id, newEmail);

        // Act
        Task<VerificationMailReservation> StoreCodeFor(Email recipient) => UseVerificationStoreAsync(store =>
            store.TryReserveVerificationMailAsync(new UserId(id), recipient, "123456", DateTime.UtcNow.AddMinutes(15), DateTime.UtcNow));
        VerificationMailReservation forOldEmail = await StoreCodeFor(oldEmail);
        string? codeAfterOldEmail = (await LoadUserAsync(id)).TwoFactorCode;
        VerificationMailReservation forNewEmail = await StoreCodeFor(newEmail);

        // Assert: the rejected code was not counted either, otherwise the second one would be rejected
        Assert.Equal(VerificationMailReservation.AddressChanged(), forOldEmail);
        Assert.Null(codeAfterOldEmail);
        Assert.Equal(VerificationMailReservationStatus.Reserved, forNewEmail.Status);
        Assert.Equal("123456", (await LoadUserAsync(id)).TwoFactorCode);
    }

    private async Task<User> LoadUserAsync(int userId)
    {
        using IServiceScope scope = fixture.Factory.Services.CreateScope();
        HermesDbContext db = scope.ServiceProvider.GetRequiredService<HermesDbContext>();
        return await db.Users.AsNoTracking().FirstAsync(u => u.Id == new UserId(userId));
    }

    private async Task ChangeEmailAsync(int userId, Email email)
    {
        User user = await LoadUserAsync(userId);
        user.ChangePrimaryEmail(email);
        using IServiceScope scope = fixture.Factory.Services.CreateScope();
        await scope.ServiceProvider.GetRequiredService<IUserRepository>().UpdateUserAsync(user);
    }

    private async Task<T> UseVerificationStoreAsync<T>(Func<IUserVerificationStore, ValueTask<T>> action)
    {
        using IServiceScope scope = fixture.Factory.Services.CreateScope();
        return await action(scope.ServiceProvider.GetRequiredService<IUserVerificationStore>());
    }
}

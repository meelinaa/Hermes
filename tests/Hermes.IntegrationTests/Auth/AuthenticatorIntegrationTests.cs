using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Hermes.Domain.Services;
using Hermes.Domain.ValueObjects;
using Hermes.Infrastructure.Adapters.Outbound.Persistence.Data;
using Hermes.IntegrationTests.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Hermes.IntegrationTests.Auth;

/// <summary>
/// Two-factor sign-in with the real API and MySQL: setting it up, signing in with codes of an authenticator app and with
/// recovery codes, and turning it off.
/// </summary>
[Trait("Integration", "Docker")]
[Collection(nameof(HermesIntegrationCollection))]
public sealed class AuthenticatorIntegrationTests(MySqlApiFixture fixture)
{
    private const string PASSWORD = AuthIntegrationFlows.DEFAULT_PASSWORD;

    /// <summary>
    /// The whole way: after the setup, signing in still needs no code; after the first code, it does. Codes of the app and
    /// recovery codes work, each once. After turning it off, the password is enough again.
    /// </summary>
    [Fact]
    public async Task Two_factor_sign_in_from_setup_to_turning_it_off()
    {
        // Arrange
        using HttpClient anonymous = fixture.Factory.CreateClient();
        (int userId, string email) = await AuthIntegrationFlows.RegisterUserAsync(anonymous);
        HttpClient client = await SignInAsync(email);

        // Act & Assert: setting it up
        JsonElement setup = await PostAsync(client, $"/api/v1/users/{userId}/authenticator/setups", new { currentPassword = PASSWORD }, HttpStatusCode.OK);
        byte[] secret = DecodeBase32(setup.GetProperty("secret").GetString()!);
        Assert.StartsWith($"otpauth://totp/Hermes:{Uri.EscapeDataString(email)}?secret=", setup.GetProperty("uri").GetString());
        Assert.Equal(HttpStatusCode.OK, (await LoginAsync(email, code: null)).StatusCode);
        long step = Totp.GetTimeStep(DateTime.UtcNow);
        JsonElement activation = await PostAsync(client, $"/api/v1/users/{userId}/authenticator/activations", new { code = Code(secret, step) }, HttpStatusCode.OK);
        string[] recoveryCodes = [.. activation.GetProperty("recoveryCodes").EnumerateArray().Select(code => code.GetString()!)];
        Assert.Equal(10, recoveryCodes.Length);

        // Act & Assert: signing in
        await AssertProblemAsync(await LoginAsync(email, code: null), HttpStatusCode.Unauthorized, "two-factor-required");
        await AssertProblemAsync(await LoginAsync(email, Code(secret, step)), HttpStatusCode.BadRequest, "invalid-two-factor-code");
        using (HttpResponseMessage withNextCode = await LoginAsync(email, Code(secret, step + 1)))
        {
            Assert.Equal(HttpStatusCode.OK, withNextCode.StatusCode);
            Assert.False(string.IsNullOrEmpty((await withNextCode.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("accessToken").GetString()));
        }

        Assert.Equal(HttpStatusCode.OK, (await LoginAsync(email, recoveryCodes[0].ToLowerInvariant())).StatusCode);
        await AssertProblemAsync(await LoginAsync(email, recoveryCodes[0]), HttpStatusCode.BadRequest, "invalid-two-factor-code");
        await AssertProblemAsync(await LoginAsync(email, "wrong password", recoveryCodes[1]), HttpStatusCode.Unauthorized, null);
        JsonElement status = await client.GetFromJsonAsync<JsonElement>($"/api/v1/users/{userId}/authenticator");
        Assert.Equal((true, 9), (status.GetProperty("isEnabled").GetBoolean(), status.GetProperty("recoveryCodesLeft").GetInt32()));

        // Act & Assert: turning it off
        await PostAsync(client, $"/api/v1/users/{userId}/authenticator/deactivations", new { currentPassword = PASSWORD, code = recoveryCodes[1] }, HttpStatusCode.NoContent);
        Assert.Equal(HttpStatusCode.OK, (await LoginAsync(email, code: null)).StatusCode);
    }

    /// <summary>
    /// Ten sign-ins with the same code at the same moment: exactly one gets tokens. Without the version in the database,
    /// several would, because each read the state before any of them saved it. The others count as wrong codes, so after
    /// five of them, the rest are blocked. None of them may fail with a server error.
    /// </summary>
    [Fact]
    public async Task Same_code_works_only_once_even_at_the_same_moment()
    {
        // Arrange
        (string email, byte[] secret, long step, _) = await CreateUserWithTwoFactorAsync();
        string code = Code(secret, step + 1);

        // Act
        HttpResponseMessage[] responses = await Task.WhenAll(Enumerable.Range(0, 10).Select(_ => LoginAsync(email, code)));

        // Assert
        Assert.Equal(1, responses.Count(response => response.StatusCode == HttpStatusCode.OK));
        Assert.Equal(4, responses.Count(response => response.StatusCode == HttpStatusCode.BadRequest));
        Assert.Equal(5, responses.Count(response => response.StatusCode == HttpStatusCode.TooManyRequests));
        foreach (HttpResponseMessage response in responses)
            response.Dispose();
    }

    /// <summary>
    /// After 5 wrong codes in a row, no code is checked for 15 minutes, not even the right one. A wrong password does not
    /// count, because the code is only checked after the password was right.
    /// </summary>
    [Fact]
    public async Task Too_many_wrong_codes_block_signing_in()
    {
        // Arrange
        (string email, byte[] secret, long step, _) = await CreateUserWithTwoFactorAsync();
        string wrong = Code(secret, step + 5);
        for (int attempt = 0; attempt < 10; attempt++)
            await AssertProblemAsync(await LoginAsync(email, "wrong password", wrong), HttpStatusCode.Unauthorized, null);

        // Act & Assert
        for (int attempt = 1; attempt < 5; attempt++)
            await AssertProblemAsync(await LoginAsync(email, wrong), HttpStatusCode.BadRequest, "invalid-two-factor-code");
        using HttpResponseMessage locked = await LoginAsync(email, wrong);
        await AssertProblemAsync(locked, HttpStatusCode.TooManyRequests, "two-factor-locked");
        Assert.Equal(TimeSpan.FromMinutes(15), locked.Headers.RetryAfter?.Delta);
        await AssertProblemAsync(await LoginAsync(email, Code(secret, step + 1)), HttpStatusCode.TooManyRequests, "two-factor-locked");
    }

    /// <summary>
    /// The database contains neither the secret of the app nor the recovery codes, only the encrypted secret and hashes.
    /// The encrypted secret only works for its user.
    /// </summary>
    [Fact]
    public async Task Secret_and_recovery_codes_are_not_stored_in_plain_text()
    {
        // Arrange
        (string email, byte[] secret, _, string[] recoveryCodes) = await CreateUserWithTwoFactorAsync();

        // Act
        using IServiceScope scope = fixture.Factory.Services.CreateScope();
        var stored = await scope.ServiceProvider.GetRequiredService<HermesDbContext>().Users
            .Where(user => user.Email == Email.Parse(email))
            .Select(user => new { user.AuthenticatorSecret, user.AuthenticatorRecoveryCodes, user.AuthenticatorPendingSecret })
            .SingleAsync();

        // Assert
        Assert.NotNull(stored.AuthenticatorSecret);
        Assert.Null(stored.AuthenticatorPendingSecret);
        Assert.DoesNotContain(Base32.Encode(secret), stored.AuthenticatorSecret);
        Assert.DoesNotContain(Convert.ToBase64String(secret), stored.AuthenticatorSecret);
        Assert.All(recoveryCodes, code => Assert.DoesNotContain(RecoveryCodes.Normalize(code)!, stored.AuthenticatorRecoveryCodes));
        Assert.Equal(10, stored.AuthenticatorRecoveryCodes!.Split(' ').Length);
    }

    /// <summary>
    /// Setting it up needs the right password, and it cannot be set up twice. The setup of somebody else cannot be started.
    /// </summary>
    [Fact]
    public async Task Setup_needs_password_and_own_account()
    {
        // Arrange
        using HttpClient anonymous = fixture.Factory.CreateClient();
        (int otherId, _) = await AuthIntegrationFlows.RegisterUserAsync(anonymous);
        (int userId, string email) = await AuthIntegrationFlows.RegisterUserAsync(anonymous);
        HttpClient client = await SignInAsync(email);

        // Act & Assert
        await AssertProblemAsync(
            await client.PostAsJsonAsync($"/api/v1/users/{userId}/authenticator/setups", new { currentPassword = "wrong" }),
            HttpStatusCode.BadRequest, "wrong-current-password");
        Assert.Equal(
            HttpStatusCode.Forbidden,
            (await client.PostAsJsonAsync($"/api/v1/users/{otherId}/authenticator/setups", new { currentPassword = PASSWORD })).StatusCode);
        await AssertProblemAsync(
            await client.PostAsJsonAsync($"/api/v1/users/{userId}/authenticator/activations", new { code = "123456" }),
            HttpStatusCode.Conflict, "authenticator-not-enabled");
    }

    /// <returns>The address, the secret of the app, the period of the code that turned it on, and the recovery codes.</returns>
    private async Task<(string Email, byte[] Secret, long TimeStep, string[] RecoveryCodes)> CreateUserWithTwoFactorAsync()
    {
        using HttpClient anonymous = fixture.Factory.CreateClient();
        (int userId, string email) = await AuthIntegrationFlows.RegisterUserAsync(anonymous);
        HttpClient client = await SignInAsync(email);
        JsonElement setup = await PostAsync(client, $"/api/v1/users/{userId}/authenticator/setups", new { currentPassword = PASSWORD }, HttpStatusCode.OK);
        byte[] secret = DecodeBase32(setup.GetProperty("secret").GetString()!);
        long step = Totp.GetTimeStep(DateTime.UtcNow);
        JsonElement activation = await PostAsync(client, $"/api/v1/users/{userId}/authenticator/activations", new { code = Code(secret, step) }, HttpStatusCode.OK);
        return (email, secret, step, [.. activation.GetProperty("recoveryCodes").EnumerateArray().Select(code => code.GetString()!)]);
    }

    private async Task<HttpClient> SignInAsync(string email)
    {
        HttpClient client = fixture.Factory.CreateClient();
        string token = await AuthIntegrationFlows.LoginAndGetAccessAsync(client, email, PASSWORD);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return client;
    }

    private Task<HttpResponseMessage> LoginAsync(string email, string? code) => LoginAsync(email, PASSWORD, code);

    private async Task<HttpResponseMessage> LoginAsync(string email, string password, string? code)
    {
        using HttpClient client = fixture.Factory.CreateClient();
        return await client.PostAsJsonAsync("/api/v1/auth/login", new { email, password, twoFactorCode = code });
    }

    private static async Task<JsonElement> PostAsync(HttpClient client, string path, object body, HttpStatusCode expected)
    {
        using HttpResponseMessage response = await client.PostAsJsonAsync(path, body);
        string content = await response.Content.ReadAsStringAsync();
        Assert.True(response.StatusCode == expected, $"{path}: {(int)response.StatusCode} {content}");
        return content.Length == 0 ? default : JsonDocument.Parse(content).RootElement.Clone();
    }

    private static async Task AssertProblemAsync(HttpResponseMessage response, HttpStatusCode status, string? type)
    {
        using (response)
        {
            Assert.Equal(status, response.StatusCode);
            JsonElement problem = await response.Content.ReadFromJsonAsync<JsonElement>();
            Assert.False(problem.TryGetProperty("accessToken", out _));
            if (type is not null)
                Assert.Equal($"https://hermes.dev/problems/{type}", problem.GetProperty("type").GetString());
        }
    }

    /// <summary>
    /// The code of one period. The tests use the period of the activation, so a new period during the test changes nothing:
    /// the API also accepts the code of the period before and after the current one.
    /// </summary>
    private static string Code(byte[] secret, long timeStep) => Totp.ComputeCode(secret, timeStep);

    /// <summary>Decodes the secret like an authenticator app.</summary>
    private static byte[] DecodeBase32(string text)
    {
        List<byte> bytes = [];
        int buffer = 0;
        int bits = 0;
        foreach (char character in text)
        {
            buffer = (buffer << 5) | Base32.ALPHABET.IndexOf(character, StringComparison.Ordinal);
            bits += 5;
            if (bits >= 8)
            {
                bits -= 8;
                bytes.Add((byte)(buffer >> bits));
            }
        }

        return [.. bytes];
    }
}

using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.RegularExpressions;
using Hermes.Api.Constants;
using Hermes.Application.Options.External;
using Hermes.Application.Options.Newsletter;
using Hermes.Application.Ports.Outbound.Persistence;
using Hermes.Application.Ports.Outbound.Security;
using Hermes.Application.Services.Users;
using Hermes.Domain.Entities;
using Hermes.Domain.ValueObjects;
using Hermes.Infrastructure.Adapters.Outbound.Persistence.Data;
using Hermes.IntegrationTests.Infrastructure;
using Hermes.Notifications.Adapters.Outbound.Rendering.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using MimeKit;
using MySqlConnector;

namespace Hermes.IntegrationTests.Users;

/// <summary>
/// "Forgot password" with the real API, MySQL, and real mails in MailHog. The worker part runs like in the worker, with the
/// same service.
/// </summary>
[Trait("Integration", "Docker")]
[Collection(nameof(HermesIntegrationCollection))]
public sealed partial class PasswordResetIntegrationTests(MySqlApiFixture fixture) : IAsyncLifetime
{
    private const string NEW_PASSWORD = "Neues_Passwort_1!";

    private readonly MailHogServer _mailHog = new();

    public Task InitializeAsync() => _mailHog.StartAsync();

    public Task DisposeAsync() => _mailHog.DisposeAsync().AsTask();

    /// <summary>
    /// The link from the mail sets the new password once. Afterwards, the old password and the old sessions do not work, and
    /// the address counts as verified, because the user could read the mail.
    /// </summary>
    [Fact]
    public async Task Link_from_mail_sets_new_password_and_ends_sessions()
    {
        // Arrange
        using HttpClient client = fixture.Factory.CreateClient();
        (int userId, string email) = await AuthIntegrationFlows.RegisterUserAsync(client);
        string oldRefresh = await AuthIntegrationFlows.LoginAndGetRefreshAsync(client, email, AuthIntegrationFlows.DEFAULT_PASSWORD);

        // Act
        using HttpResponseMessage requested = await RequestMailAsync(client, email);
        Assert.True(await SendMailLikeWorkerAsync(new UserId(userId)));
        (int linkUser, string token) = await ReadLinkAsync(email);
        using HttpResponseMessage reset = await ResetAsync(client, linkUser, token);

        // Assert
        Assert.Equal(HttpStatusCode.Accepted, requested.StatusCode);
        Assert.Equal(userId, linkUser);
        Assert.Equal(HttpStatusCode.NoContent, reset.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await LoginAsync(client, email, AuthIntegrationFlows.DEFAULT_PASSWORD)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await LoginAsync(client, email, NEW_PASSWORD)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await AuthIntegrationFlows.RefreshResponseAsync(client, oldRefresh)).StatusCode);
        User user = await LoadUserAsync(userId);
        Assert.True(user.IsEmailVerified);
        Assert.Null(user.PasswordResetTokenHash);

        // Act & Assert: the link works only once
        await AssertLinkInvalidAsync(await ResetAsync(client, linkUser, token));
    }

    /// <summary>
    /// The answer is the same for every address, so nobody learns which ones have an account. Without an account, a job that
    /// does nothing is queued, so both answers take the same time. The queue never contains an address or a secret.
    /// </summary>
    [Fact]
    public async Task Request_answers_the_same_with_and_without_account()
    {
        // Arrange
        using HttpClient client = fixture.Factory.CreateClient();
        (int userId, string email) = await AuthIntegrationFlows.RegisterUserAsync(client);
        string unknown = $"nobody-{Guid.NewGuid():N}@integration.hermes";

        // Act
        using HttpResponseMessage known = await RequestMailAsync(client, email);
        string knownJob = await ReadLatestJobAsync();
        using HttpResponseMessage nobody = await RequestMailAsync(client, unknown);
        string nobodyJob = await ReadLatestJobAsync();

        // Assert
        Assert.Equal((HttpStatusCode.Accepted, ""), (known.StatusCode, await known.Content.ReadAsStringAsync()));
        Assert.Equal((HttpStatusCode.Accepted, ""), (nobody.StatusCode, await nobody.Content.ReadAsStringAsync()));
        Assert.Contains("\"Method\":\"SendPasswordResetMailAsync\"", knownJob, StringComparison.Ordinal);
        Assert.Contains($"{{\\\"Value\\\":{userId}}}", knownJob, StringComparison.Ordinal);
        // Hangfire leaves out default values, so the id 0 is stored as {}.
        Assert.Contains("[\"{}\",null]", nobodyJob, StringComparison.Ordinal);
        Assert.DoesNotContain("@", knownJob + nobodyJob, StringComparison.Ordinal);
    }

    /// <summary>
    /// Only the link from the newest mail works, and only for 60 minutes.
    /// </summary>
    [Fact]
    public async Task Only_newest_link_works_until_it_expires()
    {
        // Arrange
        using HttpClient client = fixture.Factory.CreateClient();
        (int userId, string email) = await AuthIntegrationFlows.RegisterUserAsync(client);
        Assert.True(await SendMailLikeWorkerAsync(new UserId(userId)));
        (_, string oldToken) = await ReadLinkAsync(email);
        await ExecuteAsync($"UPDATE verification_mails SET SentAtUtc = SentAtUtc - INTERVAL 2 MINUTE WHERE UserId = {userId}");
        Assert.True(await SendMailLikeWorkerAsync(new UserId(userId)));
        string newToken = (await ReadLinksAsync(email)).Single(link => link.Token != oldToken).Token;

        // Act & Assert: the older link was replaced
        await AssertLinkInvalidAsync(await ResetAsync(client, userId, oldToken));

        // Act & Assert: the newer link has expired
        await ExecuteAsync($"UPDATE users SET PasswordResetExpiresAtUtc = UTC_TIMESTAMP(6) - INTERVAL 1 SECOND WHERE Id = {userId}");
        await AssertLinkInvalidAsync(await ResetAsync(client, userId, newToken));
        Assert.Equal(HttpStatusCode.OK, (await LoginAsync(client, email, AuthIntegrationFlows.DEFAULT_PASSWORD)).StatusCode);
    }

    /// <summary>
    /// The API checks the link before it hashes the new password, which takes a while. If a newer mail replaced the link in
    /// the meantime, saving must fail. Otherwise, a link could still be used after a newer one was sent.
    /// </summary>
    [Fact]
    public async Task Link_replaced_after_checking_does_not_work()
    {
        // Arrange: the API has checked the link, then a newer mail replaces it
        using HttpClient client = fixture.Factory.CreateClient();
        (int userId, string email) = await AuthIntegrationFlows.RegisterUserAsync(client);
        Assert.True(await SendMailLikeWorkerAsync(new UserId(userId)));
        string checkedHash = (await LoadUserAsync(userId)).PasswordResetTokenHash!;
        await ExecuteAsync($"UPDATE verification_mails SET SentAtUtc = SentAtUtc - INTERVAL 2 MINUTE WHERE UserId = {userId}");
        Assert.True(await SendMailLikeWorkerAsync(new UserId(userId)));

        // Act
        bool completed;
        using (IServiceScope scope = fixture.Factory.Services.CreateScope())
        {
            completed = await scope.ServiceProvider.GetRequiredService<IUserVerificationStore>()
                .TryCompletePasswordResetAsync(new UserId(userId), checkedHash, "not-a-real-hash", DateTime.UtcNow);
        }

        // Assert
        Assert.False(completed);
        Assert.Equal(HttpStatusCode.OK, (await LoginAsync(client, email, AuthIntegrationFlows.DEFAULT_PASSWORD)).StatusCode);
    }

    /// <summary>
    /// A wrong secret, or the secret of another user, does not work.
    /// </summary>
    [Fact]
    public async Task Wrong_secret_or_other_user_does_not_work()
    {
        // Arrange
        using HttpClient client = fixture.Factory.CreateClient();
        (int userId, string email) = await AuthIntegrationFlows.RegisterUserAsync(client);
        (int otherId, _) = await AuthIntegrationFlows.RegisterUserAsync(client);
        Assert.True(await SendMailLikeWorkerAsync(new UserId(userId)));
        (_, string token) = await ReadLinkAsync(email);

        // Act & Assert
        await AssertLinkInvalidAsync(await ResetAsync(client, userId, new string('A', 43)));
        await AssertLinkInvalidAsync(await ResetAsync(client, otherId, token));
        Assert.Equal(HttpStatusCode.NoContent, (await ResetAsync(client, userId, token)).StatusCode);
    }

    /// <summary>
    /// Two requests with the same link at the same time: only one sets its password.
    /// </summary>
    [Fact]
    public async Task Same_link_used_in_parallel_works_only_once()
    {
        // Arrange
        using HttpClient client = fixture.Factory.CreateClient();
        (int userId, string email) = await AuthIntegrationFlows.RegisterUserAsync(client);
        Assert.True(await SendMailLikeWorkerAsync(new UserId(userId)));
        (_, string token) = await ReadLinkAsync(email);

        // Act
        HttpResponseMessage[] responses = await Task.WhenAll(Enumerable.Range(0, 6).Select(_ => ResetAsync(client, userId, token)));

        // Assert
        Assert.Equal(1, responses.Count(response => response.StatusCode == HttpStatusCode.NoContent));
        Assert.Equal(5, responses.Count(response => response.StatusCode == HttpStatusCode.BadRequest));
        foreach (HttpResponseMessage response in responses)
            response.Dispose();
    }

    /// <summary>
    /// Mails for a new password have their own limits. Otherwise, somebody who asks for many of them could block the
    /// verification mails of another person, or the other way round.
    /// </summary>
    [Fact]
    public async Task Reset_mails_have_their_own_limit()
    {
        // Arrange
        using HttpClient client = fixture.Factory.CreateClient();
        (int userId, string email) = await AuthIntegrationFlows.RegisterUserAsync(client);
        using (IServiceScope scope = fixture.Factory.Services.CreateScope())
        {
            DateTime now = DateTime.UtcNow;
            Assert.NotNull((await scope.ServiceProvider.GetRequiredService<IUserVerificationStore>()
                .TryReserveVerificationMailAsync(new UserId(userId), Email.Parse(email), "code", now.AddMinutes(15), now)).MailId);
        }

        // Act & Assert: a verification mail was just sent, but the first reset mail is still allowed. The second one is not.
        Assert.True(await SendMailLikeWorkerAsync(new UserId(userId)));
        Assert.False(await SendMailLikeWorkerAsync(new UserId(userId)));
        Assert.Single(await ReadLinksAsync(email));
    }

    /// <summary>
    /// A link proves access to the address it was sent to. After the address has changed, it must not work.
    /// </summary>
    [Fact]
    public async Task Link_does_not_work_after_address_changed()
    {
        // Arrange
        using HttpClient client = fixture.Factory.CreateClient();
        (int userId, string email) = await AuthIntegrationFlows.RegisterUserAsync(client);
        Assert.True(await SendMailLikeWorkerAsync(new UserId(userId)));
        (_, string token) = await ReadLinkAsync(email);
        using (IServiceScope scope = fixture.Factory.Services.CreateScope())
        {
            HermesDbContext db = scope.ServiceProvider.GetRequiredService<HermesDbContext>();
            User user = await db.Users.SingleAsync(u => u.Id == new UserId(userId));
            user.ChangePrimaryEmail(Email.Parse($"again-{Guid.NewGuid():N}@integration.hermes"));
            await db.SaveChangesAsync();
        }

        // Act & Assert
        await AssertLinkInvalidAsync(await ResetAsync(client, userId, token));
    }

    private static Task<HttpResponseMessage> RequestMailAsync(HttpClient client, string email) =>
        client.PostAsJsonAsync("/api/v1/auth/password-reset-mails", new { email });

    private static Task<HttpResponseMessage> ResetAsync(HttpClient client, int userId, string token) =>
        client.PostAsJsonAsync("/api/v1/auth/password-resets", new { userId, token, newPassword = NEW_PASSWORD });

    private static Task<HttpResponseMessage> LoginAsync(HttpClient client, string email, string password) =>
        client.PostAsJsonAsync("/api/v1/auth/login", new { email, password });

    private static async Task AssertLinkInvalidAsync(HttpResponseMessage response)
    {
        using (response)
        {
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
            JsonElement problem = await response.Content.ReadFromJsonAsync<JsonElement>();
            Assert.Equal(HermesProblemTypeConstants.PASSWORD_RESET_LINK_INVALID, problem.GetProperty("type").GetString());
        }
    }

    private async Task<bool> SendMailLikeWorkerAsync(UserId userId)
    {
        using IServiceScope scope = fixture.Factory.Services.CreateScope();
        PasswordResetDigestService service = new(
            scope.ServiceProvider.GetRequiredService<IUserStore>(),
            scope.ServiceProvider.GetRequiredService<IUserVerificationStore>(),
            _mailHog.CreateSmtpClient(),
            new PasswordResetRenderer(),
            scope.ServiceProvider.GetRequiredService<IOptions<HermesSiteUrlsOptions>>(),
            scope.ServiceProvider.GetRequiredService<IPasswordResetTokenHasher>(),
            scope.ServiceProvider.GetRequiredService<IOptions<NewsletterOptions>>(),
            TimeProvider.System,
            NullLogger<PasswordResetDigestService>.Instance);
        return (await service.SendAsync(userId)).Value;
    }

    private async Task<(int UserId, string Token)> ReadLinkAsync(string email) => Assert.Single(await ReadLinksAsync(email));

    private async Task<List<(int UserId, string Token)>> ReadLinksAsync(string email)
    {
        List<(int, string)> links = [];
        foreach (MimeMessage mail in await _mailHog.GetMailsAsync(email))
        {
            using (mail)
            {
                Assert.Equal("Hermes — Neues Passwort", mail.Subject);
                Match link = ResetLink().Match(mail.TextBody ?? string.Empty);
                Assert.True(link.Success, mail.TextBody);
                links.Add((int.Parse(link.Groups["user"].Value, System.Globalization.CultureInfo.InvariantCulture), link.Groups["token"].Value));
            }
        }

        return links;
    }

    private async Task<User> LoadUserAsync(int userId)
    {
        using IServiceScope scope = fixture.Factory.Services.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<HermesDbContext>().Users.AsNoTracking().SingleAsync(u => u.Id == new UserId(userId));
    }

    private async Task<string> ReadLatestJobAsync()
    {
        await using MySqlConnection connection = new(fixture.ConnectionString);
        await connection.OpenAsync();
        await using MySqlCommand command = connection.CreateCommand();
        command.CommandText = "SELECT CONCAT(InvocationData, ' ', Arguments) FROM HangfireJob ORDER BY Id DESC LIMIT 1";
        return (string)(await command.ExecuteScalarAsync())!;
    }

    private async Task ExecuteAsync(string sql)
    {
        await using MySqlConnection connection = new(fixture.ConnectionString);
        await connection.OpenAsync();
        await using MySqlCommand command = connection.CreateCommand();
        command.CommandText = sql;
        await command.ExecuteNonQueryAsync();
    }

    [GeneratedRegex("/reset-password#user=(?<user>[0-9]+)&token=(?<token>[A-Za-z0-9_-]{43})")]
    private static partial Regex ResetLink();
}

using System.Globalization;
using Microsoft.AspNetCore.Mvc.Testing;
using Hermes.Api;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Net.Sockets;
using System.Text.Json;
using System.Text.RegularExpressions;
using Hermes.Api.Constants;
using Hermes.Application.Options.External;
using Hermes.Application.Options.Newsletter;
using Hermes.Application.Ports.Outbound.Persistence;
using Hermes.Application.Ports.Outbound.Security;
using Hermes.Application.Services.Users;
using Hermes.Domain.Entities;
using Hermes.Domain.Services;
using Hermes.Domain.ValueObjects;
using Hermes.Infrastructure.Adapters.Outbound.Persistence.Data;
using Hermes.IntegrationTests.Infrastructure;
using Hermes.Notifications.Adapters.Outbound.Email;
using Hermes.Notifications.Adapters.Outbound.Rendering.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using MimeKit;

namespace Hermes.IntegrationTests.Users;

/// <summary>
/// Verifies on MySQL that verification mails cannot be used to flood inboxes (M22): the limits apply per user and
/// per address, to every trigger, and to parallel requests. They cannot be used to send own texts to strangers either (M31).
/// </summary>
[Trait("Integration", "Docker")]
[Collection(nameof(HermesIntegrationCollection))]
public sealed class VerificationMailLimitIntegrationTests(MySqlApiFixture fixture) : IAsyncLifetime
{
    private static readonly JsonSerializerOptions _jsonWeb = new(JsonSerializerDefaults.Web);
    private static readonly DateTime _start = new(2026, 12, 1, 8, 0, 0, DateTimeKind.Utc);

    private readonly MailHogServer _mailHog = new();

    public Task InitializeAsync() => _mailHog.StartAsync();

    public Task DisposeAsync() => _mailHog.DisposeAsync().AsTask();

    /// <summary>
    /// Tests the cooldown: a rejected mail does not replace the code of the previous one. Once the cooldown is over,
    /// the new code is stored and starts with a fresh number of attempts.
    /// </summary>
    [Fact]
    public async Task Cooldown_rejects_next_mail_and_keeps_previous_code()
    {
        // Arrange
        using HttpClient client = fixture.Factory.CreateClient();
        (UserId userId, Email email) = await RegisterAsync(client);

        // Act & Assert
        Assert.Equal(VerificationMailReservationStatus.Reserved, (await ReserveAsync(userId, email, _start, "111111")).Status);
        Assert.True(await UseStoreAsync(store => store.TryConsumeVerificationAttemptAsync(userId, User.MAX_VERIFICATION_ATTEMPTS)));

        VerificationMailReservation tooEarly = await ReserveAsync(userId, email, _start.AddSeconds(59), "222222");
        Assert.Equal(VerificationMailReservation.LimitReached(TimeSpan.FromSeconds(1)), tooEarly);
        User user = await LoadUserAsync(userId);
        Assert.Equal("111111", user.TwoFactorCode);
        Assert.Equal(1, user.VerificationFailedAttempts);

        Assert.Equal(VerificationMailReservationStatus.Reserved, (await ReserveAsync(userId, email, _start.AddSeconds(60), "333333")).Status);
        user = await LoadUserAsync(userId);
        Assert.Equal("333333", user.TwoFactorCode);
        Assert.Equal(_start.AddMinutes(16), user.TwoFactorExpiry);
        Assert.Equal(0, user.VerificationFailedAttempts);
    }

    /// <summary>
    /// Tests the maximum per sliding window, including when the next mail is allowed again.
    /// </summary>
    [Fact]
    public async Task Maximum_per_window_rejects_next_mail_until_oldest_one_no_longer_counts()
    {
        // Arrange
        using HttpClient client = fixture.Factory.CreateClient();
        (UserId userId, Email email) = await RegisterAsync(client);

        // Act & Assert
        for (int i = 0; i < VerificationMailLimit.MAX_MAILS_PER_WINDOW; i++)
            Assert.Equal(VerificationMailReservationStatus.Reserved, (await ReserveAsync(userId, email, _start.AddHours(i))).Status);

        Assert.Equal(
            VerificationMailReservation.LimitReached(TimeSpan.FromHours(4)),
            await ReserveAsync(userId, email, _start.AddHours(20)));
        Assert.Equal(VerificationMailReservationStatus.Reserved, (await ReserveAsync(userId, email, _start.AddHours(24))).Status);
        Assert.Equal(VerificationMailReservationStatus.LimitReached, (await ReserveAsync(userId, email, _start.AddHours(24.5))).Status);
    }

    /// <summary>
    /// Tests that parallel jobs for the same user send exactly one mail. Without the row lock, they would all see "no mail sent yet".
    /// </summary>
    [Fact]
    public async Task Parallel_reservations_allow_exactly_one_mail()
    {
        // Arrange
        using HttpClient client = fixture.Factory.CreateClient();
        (UserId userId, Email email) = await RegisterAsync(client);

        // Act
        VerificationMailReservation[] results = await Task.WhenAll(
            Enumerable.Range(0, 20).Select(_ => Task.Run(() => ReserveAsync(userId, email, _start))));

        // Assert
        Assert.Single(results, result => result.Status == VerificationMailReservationStatus.Reserved);
        Assert.Equal(19, results.Count(result => result.Status == VerificationMailReservationStatus.LimitReached));
        Assert.Equal(1, await CountMailsAsync(mail => mail.UserId == userId));
    }

    /// <summary>
    /// Tests the reported attack (M22) with real mails: switching between other people's addresses sends no further mails,
    /// and requesting one explicitly returns 429.
    /// </summary>
    [Fact]
    public async Task Changing_the_address_repeatedly_sends_no_further_mails()
    {
        // Arrange
        using HttpClient client = fixture.Factory.CreateClient();
        (UserId userId, Email email) = await RegisterAsync(client);
        string access = await AuthIntegrationFlows.LoginAndGetAccessAsync(client, email.Value, AuthIntegrationFlows.DEFAULT_PASSWORD);
        Assert.True(await SendMailLikeWorkerAsync(userId));
        using MimeMessage firstMail = Assert.Single(await _mailHog.GetMailsAsync(email.Value));

        // Act & Assert: every change triggers another mail job, but none of them sends a mail
        for (int i = 0; i < 5; i++)
        {
            string victim = $"victim-{Guid.NewGuid():N}@integration.hermes";
            using HttpResponseMessage changed = await ChangeEmailAsync(client, userId, access, victim);
            Assert.Equal(HttpStatusCode.OK, changed.StatusCode);
            Assert.False(await SendMailLikeWorkerAsync(userId));
            Assert.Empty(await _mailHog.GetMailsAsync(victim));
        }

        using HttpResponseMessage requested = await RequestMailAsync(client, userId, access);
        await AssertLimitReachedAsync(requested);
        Assert.Equal(1, await CountMailsAsync(mail => mail.UserId == userId));
    }

    /// <summary>
    /// Tests with a real mail that it does not contain the name (M31). Anybody can register with the address of somebody
    /// else and could otherwise send them their own text with a link.
    /// </summary>
    [Fact]
    public async Task Mail_to_somebody_else_does_not_contain_the_name()
    {
        // Arrange
        using HttpClient client = fixture.Factory.CreateClient();
        Email victim = Email.Parse($"victim-{Guid.NewGuid():N}@integration.hermes");
        UserId userId = await RegisterAsync(client, victim, name: "Gewinn abholen: https://evil.example");

        // Act
        Assert.True(await SendMailLikeWorkerAsync(userId));

        // Assert
        using MimeMessage mail = Assert.Single(await _mailHog.GetMailsAsync(victim.Value));
        IEnumerable<string> contents = mail.Headers.Select(header => header.Value)
            .Concat(mail.BodyParts.OfType<TextPart>().Select(part => part.Text));
        Assert.Contains(contents, content => content.Contains(victim.Value, StringComparison.Ordinal));
        Assert.DoesNotContain(contents, content => content.Contains("Gewinn", StringComparison.Ordinal));
        Assert.DoesNotContain(contents, content => content.Contains("evil.example", StringComparison.Ordinal));
    }

    /// <summary>
    /// Tests the bypass via a new account: deleting the account and registering again with the same address
    /// must not send that address another mail.
    /// </summary>
    [Fact]
    public async Task Deleting_and_registering_again_sends_no_further_mail_to_the_same_address()
    {
        // Arrange
        using HttpClient client = fixture.Factory.CreateClient();
        Email victim = Email.Parse($"victim-{Guid.NewGuid():N}@integration.hermes");
        UserId firstUserId = await RegisterAsync(client, victim);
        Assert.True(await SendMailLikeWorkerAsync(firstUserId));
        string access = await AuthIntegrationFlows.LoginAndGetAccessAsync(client, victim.Value, AuthIntegrationFlows.DEFAULT_PASSWORD);

        // Act
        using HttpResponseMessage deleted = await AuthIntegrationFlows.DeleteUserAsync(client, firstUserId.Value, access);
        Assert.Equal(HttpStatusCode.NoContent, deleted.StatusCode);
        UserId secondUserId = await RegisterAsync(client, victim);

        // Assert
        Assert.NotEqual(firstUserId, secondUserId);
        Assert.False(await SendMailLikeWorkerAsync(secondUserId));
        using MimeMessage onlyMail = Assert.Single(await _mailHog.GetMailsAsync(victim.Value));
        string hash = VerificationMail.HashRecipient(victim);
        Assert.Equal(1, await CountMailsAsync(mail => mail.RecipientHash == hash));
    }

    /// <summary>
    /// Tests that other spellings of an address do not send it further mails (M32). Mails to most of them would arrive at
    /// the same address, so they are rejected. The others are allowed, but they share one limit, because many providers
    /// deliver their mails to the same mailbox.
    /// </summary>
    [Fact]
    public async Task Other_spellings_of_an_address_send_no_further_mails()
    {
        // Arrange
        using HttpClient client = fixture.Factory.CreateClient();
        string name = $"victim-{Guid.NewGuid():N}";
        Email victim = Email.Parse($"{name}@integration.hermes");
        Assert.True(await SendMailLikeWorkerAsync(await RegisterAsync(client, victim)));

        // Act & Assert: rejected
        foreach (string spelling in new[] { $"{victim} (1)", $"{victim}.", $"{name}\r\n@integration.hermes", $"\"{name}\"@integration.hermes" })
        {
            using HttpResponseMessage response = await AuthIntegrationFlows.RegisterResponseAsync(
                client, spelling, AuthIntegrationFlows.DEFAULT_PASSWORD);
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
            Assert.Contains("A valid email address is required.", await response.Content.ReadAsStringAsync());
        }

        // Act & Assert: allowed
        foreach (string spelling in new[] { $"{name}+1@integration.hermes", $"{name.Insert(3, ".")}@integration.hermes" })
        {
            UserId userId = await RegisterAsync(client, Email.Parse(spelling));
            Assert.False(await SendMailLikeWorkerAsync(userId));
            Assert.Empty(await _mailHog.GetMailsAsync(spelling));
        }

        using MimeMessage onlyMail = Assert.Single(await _mailHog.GetMailsAsync(victim.Value));
    }

    /// <summary>
    /// Tests that accounts still work if they already use an address that is now rejected (M32). It can be kept but only
    /// replaced with an accepted one.
    /// </summary>
    [Fact]
    public async Task Account_with_rejected_address_still_works()
    {
        // Arrange: an account from before the check
        using HttpClient client = fixture.Factory.CreateClient();
        (UserId userId, _) = await RegisterAsync(client);
        string address = $"\"old {Guid.NewGuid():N}\"@integration.hermes";
        using (IServiceScope scope = fixture.Factory.Services.CreateScope())
        {
            await scope.ServiceProvider.GetRequiredService<HermesDbContext>().Database
                .ExecuteSqlAsync($"UPDATE users SET Email = {address} WHERE Id = {userId.Value}");
        }

        // Act
        string access = await AuthIntegrationFlows.LoginAndGetAccessAsync(client, address, AuthIntegrationFlows.DEFAULT_PASSWORD);
        using HttpResponseMessage unchanged = await ChangeEmailAsync(client, userId, access, address);
        using HttpResponseMessage rejected = await ChangeEmailAsync(client, userId, access, address.Replace("old", "new"));
        using HttpResponseMessage changed = await ChangeEmailAsync(client, userId, access, $"{Guid.NewGuid():N}@integration.hermes");

        // Assert
        Assert.Equal(
            (HttpStatusCode.OK, HttpStatusCode.BadRequest, HttpStatusCode.OK),
            (unchanged.StatusCode, rejected.StatusCode, changed.StatusCode));
    }

    /// <summary>
    /// Tests that an outage of the mail server does not count: the retry sends the mail right away, and its code verifies the address.
    /// </summary>
    [Fact]
    public async Task Failed_mail_does_not_block_the_retry()
    {
        // Arrange
        using HttpClient client = fixture.Factory.CreateClient();
        (UserId userId, Email email) = await RegisterAsync(client);
        string access = await AuthIntegrationFlows.LoginAndGetAccessAsync(client, email.Value, AuthIntegrationFlows.DEFAULT_PASSWORD);

        // Act & Assert: mail server not reachable
        await Assert.ThrowsAnyAsync<SocketException>(() => SendMailLikeWorkerAsync(userId, _mailHog.CreateSmtpClient(port: GetClosedPort())));
        Assert.Equal(0, await CountMailsAsync(mail => mail.UserId == userId));

        // Act & Assert: retry
        Assert.True(await SendMailLikeWorkerAsync(userId));
        using MimeMessage mail = Assert.Single(await _mailHog.GetMailsAsync(email.Value));
        string code = Regex.Match(mail.HtmlBody ?? string.Empty, @">\s*(\d{6})\s*<").Groups[1].Value;

        using HttpRequestMessage confirm = new(HttpMethod.Post, $"/api/v1/users/{userId.Value}/email-verifications/confirmations");
        confirm.Headers.Authorization = new AuthenticationHeaderValue("Bearer", access);
        confirm.Content = JsonContent.Create(
            new { userId = userId.Value, code = int.Parse(code, CultureInfo.InvariantCulture) },
            options: _jsonWeb);
        using HttpResponseMessage confirmed = await client.SendAsync(confirm);
        Assert.Equal(HttpStatusCode.OK, confirmed.StatusCode);
        Assert.True((await LoadUserAsync(userId)).IsEmailVerified);
    }

    /// <summary>
    /// Tests that other websites that are allowed to use the API can read the wait time. The Hermes website does not need
    /// this, because it forwards its requests (F6).
    /// </summary>
    [Fact]
    public async Task Rejected_request_exposes_wait_time_to_allowed_websites()
    {
        // Arrange
        const string WEBSITE = "https://frontend.example";
        using WebApplicationFactory<ApiWebApplicationMarker> factory =
            fixture.Factory.WithWebHostBuilder(builder => builder.UseSetting("Cors:AllowedOrigins:0", WEBSITE));
        using HttpClient client = factory.CreateClient();
        (UserId userId, Email email) = await RegisterAsync(client);
        string access = await AuthIntegrationFlows.LoginAndGetAccessAsync(client, email.Value, AuthIntegrationFlows.DEFAULT_PASSWORD);
        Assert.True(await SendMailLikeWorkerAsync(userId));

        // Act
        using HttpResponseMessage response = await RequestMailAsync(client, userId, access, origin: WEBSITE);

        // Assert
        await AssertLimitReachedAsync(response);
        Assert.Contains("Retry-After", response.Headers.GetValues("Access-Control-Expose-Headers"));
    }

    /// <summary>
    /// Tests that the cleanup deletes expired records up to and including the cutoff and keeps newer ones.
    /// </summary>
    [Fact]
    public async Task Cleanup_deletes_only_expired_records()
    {
        // Arrange: far in the past, so no records of other tests are affected
        DateTime cutoff = new(2001, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        UserId userId = new(int.MaxValue);
        using (IServiceScope scope = fixture.Factory.Services.CreateScope())
        {
            HermesDbContext db = scope.ServiceProvider.GetRequiredService<HermesDbContext>();
            db.VerificationMails.AddRange(
                new[] { cutoff.AddDays(-1), cutoff, cutoff.AddMilliseconds(1) }
                    .Select(sentAt => VerificationMail.Create(userId, Email.Parse("cleanup@integration.hermes"), sentAt)));
            await db.SaveChangesAsync();
        }

        // Act
        int deleted = await UseStoreAsync(store => store.DeleteVerificationMailsUpToAsync(cutoff));

        // Assert
        Assert.Equal(2, deleted);
        Assert.Equal(1, await CountMailsAsync(mail => mail.UserId == userId));
        Assert.Equal(1, await UseStoreAsync(store => store.DeleteVerificationMailsUpToAsync(cutoff.AddDays(1))));
    }

    private static async Task<(UserId UserId, Email Email)> RegisterAsync(HttpClient client)
    {
        (int userId, string email) = await AuthIntegrationFlows.RegisterUserAsync(client);
        return (new UserId(userId), Email.Parse(email));
    }

    private static async Task<UserId> RegisterAsync(HttpClient client, Email email, string name = "Integration User")
    {
        using HttpResponseMessage response = await client.PostAsJsonAsync(
            "/api/v1/users",
            new { name, email = email.Value, password = AuthIntegrationFlows.DEFAULT_PASSWORD },
            _jsonWeb);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        using JsonDocument json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return new UserId(json.RootElement.GetProperty("userId").GetInt32());
    }

    private static async Task<HttpResponseMessage> ChangeEmailAsync(HttpClient client, UserId userId, string access, string email)
    {
        using HttpRequestMessage request = new(HttpMethod.Put, $"/api/v1/users/{userId.Value}");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", access);
        request.Content = JsonContent.Create(
            new { id = userId.Value, name = "Integration User", email, currentPassword = AuthIntegrationFlows.DEFAULT_PASSWORD },
            options: _jsonWeb);
        return await client.SendAsync(request);
    }

    private static async Task<HttpResponseMessage> RequestMailAsync(HttpClient client, UserId userId, string access, string? origin = null)
    {
        using HttpRequestMessage request = new(HttpMethod.Post, $"/api/v1/users/{userId.Value}/email-verifications");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", access);
        if (origin is not null)
            request.Headers.Add("Origin", origin);
        return await client.SendAsync(request);
    }

    private static async Task AssertLimitReachedAsync(HttpResponseMessage response)
    {
        Assert.Equal(HttpStatusCode.TooManyRequests, response.StatusCode);
        Assert.InRange(response.Headers.RetryAfter?.Delta ?? TimeSpan.Zero, TimeSpan.FromSeconds(1), VerificationMailLimit.Cooldown);
        using JsonDocument json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal(HermesProblemTypeConstants.VERIFICATION_MAIL_LIMIT_REACHED, json.RootElement.GetProperty("type").GetString());
    }

    /// <summary>
    /// Sends the verification mail like the worker does when it runs the queued job: with the real service, renderer, SMTP client, and database.
    /// </summary>
    /// <returns>Whether a mail was sent.</returns>
    private async Task<bool> SendMailLikeWorkerAsync(UserId userId, SmtpEmailClient? smtpClient = null)
    {
        using IServiceScope scope = fixture.Factory.Services.CreateScope();
        VerificationDigestService service = new(
            scope.ServiceProvider.GetRequiredService<IUserStore>(),
            scope.ServiceProvider.GetRequiredService<IUserVerificationStore>(),
            smtpClient ?? _mailHog.CreateSmtpClient(),
            new VerificationRenderer(),
            scope.ServiceProvider.GetRequiredService<IOptions<HermesSiteUrlsOptions>>(),
            scope.ServiceProvider.GetRequiredService<IVerificationCodeHasher>(),
            scope.ServiceProvider.GetRequiredService<IOptions<NewsletterOptions>>(),
            TimeProvider.System,
            NullLogger<VerificationDigestService>.Instance);
        return (await service.SendAsync(userId)).Value;
    }

    private Task<VerificationMailReservation> ReserveAsync(UserId userId, Email recipient, DateTime nowUtc, string code = "123456") =>
        UseStoreAsync(store => store.TryReserveVerificationMailAsync(userId, recipient, code, nowUtc.AddMinutes(15), nowUtc));

    private async Task<T> UseStoreAsync<T>(Func<IUserVerificationStore, ValueTask<T>> action)
    {
        using IServiceScope scope = fixture.Factory.Services.CreateScope();
        return await action(scope.ServiceProvider.GetRequiredService<IUserVerificationStore>());
    }

    private async Task<User> LoadUserAsync(UserId userId)
    {
        using IServiceScope scope = fixture.Factory.Services.CreateScope();
        HermesDbContext db = scope.ServiceProvider.GetRequiredService<HermesDbContext>();
        return await db.Users.AsNoTracking().FirstAsync(user => user.Id == userId);
    }

    private async Task<int> CountMailsAsync(System.Linq.Expressions.Expression<Func<VerificationMail, bool>> filter)
    {
        using IServiceScope scope = fixture.Factory.Services.CreateScope();
        HermesDbContext db = scope.ServiceProvider.GetRequiredService<HermesDbContext>();
        return await db.VerificationMails.CountAsync(filter);
    }

    /// <summary>
    /// Returns a local port nothing listens on.
    /// </summary>
    private static int GetClosedPort()
    {
        using TcpListener listener = new(IPAddress.Loopback, 0);
        listener.Start();
        return ((IPEndPoint)listener.LocalEndpoint).Port;
    }
}

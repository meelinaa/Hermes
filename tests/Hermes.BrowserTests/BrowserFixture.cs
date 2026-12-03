using System.Collections.Concurrent;
using Hermes.Application.Ports.Outbound.Security;
using Hermes.Domain.Entities;
using Hermes.Domain.Enums;
using Hermes.Domain.ValueObjects;
using Hermes.Infrastructure.Adapters.Outbound.Persistence.Data;
using Hermes.IntegrationTests.Infrastructure;
using Hermes.WebFrontend.Middleware;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Playwright;
using MySqlConnector;
using Testcontainers.MySql;

namespace Hermes.BrowserTests;

/// <summary>
/// The real API and website on free ports, with MySQL in a container. The tests use the installed Microsoft Edge, so no
/// browser has to be downloaded. GitHub's Ubuntu image contains it as well.
/// </summary>
public sealed class BrowserFixture : IAsyncLifetime
{
    private const float TIMEOUT_IN_MILLISECONDS = 30_000;
    private const float FIRST_START_TIMEOUT_IN_MILLISECONDS = 180_000;

    private readonly MySqlContainer _mySql = new MySqlBuilder(MySqlTestImage.Name).WithCleanUp(true).Build();

    private HermesApiWebApplicationFactory _api = null!;
    private WebsiteFactory _website = null!;
    private IPlaywright _playwright = null!;
    private IBrowser _browser = null!;
    private string _websiteAddress = null!;

    /// <summary>
    /// The website as during development, because only then does it find the files of the app without publishing them.
    /// </summary>
    private sealed class WebsiteFactory(string apiAddress) : WebApplicationFactory<SecurityHeadersMiddleware>
    {
        protected override void ConfigureWebHost(IWebHostBuilder builder) =>
            builder.UseEnvironment("Development").UseSetting("ApiBaseUrl", apiAddress);
    }

    public async Task InitializeAsync()
    {
        await _mySql.StartAsync();
        await HermesDatabaseMigrationService.MigrateAsync(_mySql.GetConnectionString());
        _api = new HermesApiWebApplicationFactory(_mySql.GetConnectionString());
        _website = new WebsiteFactory(Start(_api));
        _websiteAddress = Start(_website);

        _playwright = await Playwright.CreateAsync();
        _browser = await _playwright.Chromium.LaunchAsync(new BrowserTypeLaunchOptions { Channel = "msedge" });
        Assertions.SetDefaultExpectTimeout(TIMEOUT_IN_MILLISECONDS);
        await StartAppAsync();
    }

    public async Task DisposeAsync()
    {
        await _browser.DisposeAsync();
        _playwright.Dispose();
        await _website.DisposeAsync();
        await _api.DisposeAsync();
        await _mySql.DisposeAsync();
    }

    /// <summary>
    /// Opens a browser without any cookies or stored data, like a new visitor. It is in Berlin, so times are the same on every
    /// computer.
    /// </summary>
    /// <param name="language">The language of the browser.</param>
    public async Task<IBrowserContext> OpenBrowserAsync(string language = "de-DE")
    {
        IBrowserContext context = await _browser.NewContextAsync(
            new BrowserNewContextOptions { BaseURL = _websiteAddress, Locale = language, TimezoneId = "Europe/Berlin" });
        context.SetDefaultTimeout(TIMEOUT_IN_MILLISECONDS);
        return context;
    }

    /// <summary>
    /// Marks the address as verified, which active newsletters require.
    /// </summary>
    public Task VerifyEmailAsync(string email) => UpdateUserAsync(email, "IsEmailVerified = 1");

    /// <summary>
    /// Saves the code that verifies the address. Otherwise, the worker creates and sends it.
    /// </summary>
    public async Task SaveVerificationCodeAsync(string email, string code)
    {
        using IServiceScope scope = _api.Services.CreateScope();
        HermesDbContext db = scope.ServiceProvider.GetRequiredService<HermesDbContext>();
        Email address = Email.Parse(email);
        User user = await db.Users.SingleAsync(user => user.Email == address);
        string hash = scope.ServiceProvider.GetRequiredService<IVerificationCodeHasher>().Hash(user.Id, code);
        DateTime expiry = DateTime.UtcNow.AddMinutes(10);
        await db.Users.Where(entity => entity.Id == user.Id).ExecuteUpdateAsync(setters => setters
            .SetProperty(entity => entity.TwoFactorCode, hash)
            .SetProperty(entity => entity.TwoFactorExpiry, expiry));
    }

    /// <summary>
    /// Saves a link for a new password and returns its user id. Otherwise, the worker creates and sends it.
    /// </summary>
    public async Task<int> SavePasswordResetLinkAsync(string email, string token)
    {
        using IServiceScope scope = _api.Services.CreateScope();
        HermesDbContext db = scope.ServiceProvider.GetRequiredService<HermesDbContext>();
        Email address = Email.Parse(email);
        User user = await db.Users.SingleAsync(user => user.Email == address);
        string hash = scope.ServiceProvider.GetRequiredService<IPasswordResetTokenHasher>().Hash(user.Id, token);
        DateTime expiry = DateTime.UtcNow.AddMinutes(60);
        await db.Users.Where(entity => entity.Id == user.Id).ExecuteUpdateAsync(setters => setters
            .SetProperty(entity => entity.PasswordResetTokenHash, hash)
            .SetProperty(entity => entity.PasswordResetExpiresAtUtc, expiry));
        return user.Id.Value;
    }

    /// <summary>
    /// Adds a delivery of the only newsletter of a user, as the worker would after sending it or after the last failed
    /// attempt.
    /// </summary>
    public async Task AddDeliveryAsync(string email, DateTime slotUtc, bool sent)
    {
        using IServiceScope scope = _api.Services.CreateScope();
        HermesDbContext db = scope.ServiceProvider.GetRequiredService<HermesDbContext>();
        Email address = Email.Parse(email);
        User user = await db.Users.SingleAsync(user => user.Email == address);
        NewsletterSubscription newsletter = await db.NewsletterSubscriptions.SingleAsync(newsletter => newsletter.UserId == user.Id);
        NotificationLog delivery = NotificationLog.Create(user.Id, DeliveryChannel.Email, slotUtc, newsletter.Id, slotUtc);
        if (sent)
            delivery.MarkAsSent(slotUtc.AddSeconds(5));
        else
            delivery.MarkAsFailed("Test");
        db.NotificationLogs.Add(delivery);
        await db.SaveChangesAsync();
    }

    /// <summary>
    /// Starts the app once, because the first time after building takes much longer. Otherwise, the first test could fail.
    /// </summary>
    /// <exception cref="InvalidOperationException">The app did not start. The message contains the problems in the browser.</exception>
    private async Task StartAppAsync()
    {
        const string NOT_FINISHED = "not finished";
        await using IBrowserContext context = await OpenBrowserAsync();
        IPage page = await context.NewPageAsync();

        ConcurrentDictionary<string, string> problems = new();
        page.Request += (_, request) => problems[request.Url] = NOT_FINISHED;
        page.Response += (_, response) => problems[response.Url] = response.Ok ? NOT_FINISHED : $"status {response.Status}";
        page.RequestFinished += (_, request) => problems.TryRemove(KeyValuePair.Create(request.Url, NOT_FINISHED));
        page.RequestFailed += (_, request) => problems[request.Url] = request.Failure ?? "failed";
        page.PageError += (_, error) => problems[error] = "error";
        page.Console += (_, message) =>
        {
            if (message.Type == "error")
                problems[message.Text] = "error in the console";
        };

        try
        {
            await page.GotoAsync("/login", new PageGotoOptions { Timeout = FIRST_START_TIMEOUT_IN_MILLISECONDS });
            await page.GetByLabel("E-Mail-Adresse").WaitForAsync(new LocatorWaitForOptions { Timeout = FIRST_START_TIMEOUT_IN_MILLISECONDS });
        }
        catch (TimeoutException exception)
        {
            IEnumerable<string> lines = problems.Select(problem => $"{problem.Key}: {problem.Value}");
            throw new InvalidOperationException($"The app did not start.\n{string.Join('\n', lines)}", exception);
        }
    }

    private async Task UpdateUserAsync(string email, string changes)
    {
        await using MySqlConnection connection = new(_mySql.GetConnectionString());
        await connection.OpenAsync();
        await using MySqlCommand command = new($"UPDATE users SET {changes} WHERE Email = @email", connection);
        command.Parameters.AddWithValue("email", email);
        Assert.Equal(1, await command.ExecuteNonQueryAsync());
    }

    /// <returns>The address of the server.</returns>
    private static string Start<T>(WebApplicationFactory<T> factory) where T : class
    {
        factory.UseKestrel(0);
        factory.StartServer();
        return factory.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.Single();
    }
}

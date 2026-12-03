using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Hangfire;
using Hangfire.States;
using Hangfire.Storage;
using Hermes.Api;
using Hermes.IntegrationTests.Infrastructure;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using MySqlConnector;

namespace Hermes.IntegrationTests.Dashboard;

/// <summary>
/// The Hangfire dashboard of the API, with the real storage in MySQL. Outside of development, it is off until a password
/// is set (see <c>HangfireDashboardAccessTests</c> for development).
/// </summary>
[Trait("Integration", "Docker")]
[Collection(nameof(HermesIntegrationCollection))]
public sealed partial class HangfireDashboardIntegrationTests(MySqlApiFixture fixture)
{
    private const string PASSWORD = "dashboard-password-for-tests";

    [Fact]
    public async Task Dashboard_Should_NotExist_When_NoPasswordIsSet()
    {
        using HttpClient client = fixture.Factory.CreateClient();

        using HttpResponseMessage response = await client.GetAsync("/hangfire");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task Dashboard_Should_AskForPassword_When_RequestHasNone()
    {
        using WebApplicationFactory<ApiWebApplicationMarker> api = WithDashboard();
        using HttpClient client = api.CreateClient();

        using HttpResponseMessage response = await client.GetAsync("/hangfire");

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        AuthenticationHeaderValue challenge = Assert.Single(response.Headers.WwwAuthenticate);
        Assert.Equal("Basic", challenge.Scheme);
    }

    [Theory]
    [InlineData("admin", "wrong-password-for-tests")]
    [InlineData("other", PASSWORD)]
    [InlineData("Admin", PASSWORD)]
    [InlineData("admin", "DASHBOARD-PASSWORD-FOR-TESTS")]
    [InlineData("admin", PASSWORD + " ")]
    [InlineData("admin", "")]
    public async Task Dashboard_Should_RejectWrongCredentials(string userName, string password)
    {
        using WebApplicationFactory<ApiWebApplicationMarker> api = WithDashboard();
        using HttpClient client = CreateClient(api, userName, password);

        using HttpResponseMessage response = await client.GetAsync("/hangfire");

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    /// <summary>
    /// Most pages query the storage with variables in SQL. Without "Allow User Variables", they failed with 500.
    /// </summary>
    [Theory]
    [InlineData("/hangfire")]
    [InlineData("/hangfire/jobs/enqueued")]
    [InlineData("/hangfire/jobs/scheduled")]
    [InlineData("/hangfire/jobs/processing")]
    [InlineData("/hangfire/jobs/succeeded")]
    [InlineData("/hangfire/jobs/failed")]
    [InlineData("/hangfire/jobs/deleted")]
    [InlineData("/hangfire/jobs/awaiting")]
    [InlineData("/hangfire/recurring")]
    [InlineData("/hangfire/retries")]
    [InlineData("/hangfire/servers")]
    public async Task Dashboard_Should_ShowJobs_When_CredentialsAreRight(string path)
    {
        using WebApplicationFactory<ApiWebApplicationMarker> api = WithDashboard();
        using HttpClient client = CreateClient(api);
        ScheduleJob(api);

        using HttpResponseMessage response = await client.GetAsync(path);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("text/html", response.Content.Headers.ContentType?.MediaType);
        string page = await response.Content.ReadAsStringAsync();
        Assert.Contains("Hermes Jobs", page, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Dashboard_Should_NotShowTheDatabase()
    {
        using WebApplicationFactory<ApiWebApplicationMarker> api = WithDashboard();
        using HttpClient client = CreateClient(api);
        MySqlConnectionStringBuilder database = new(fixture.ConnectionString);

        string page = await client.GetStringAsync("/hangfire");

        Assert.DoesNotContain($"{database.Server}@{database.Database}", page, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain($"{database.Server}:{database.Port}", page, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// The policy of the dashboard allows the style of its charts by its hash. An update of Hangfire can change the style.
    /// Then this test fails, and the hash in <c>SecurityHeadersMiddleware</c> must be replaced.
    /// </summary>
    [Fact]
    public async Task ContentSecurityPolicy_Should_AllowTheStyleOfTheCharts()
    {
        using WebApplicationFactory<ApiWebApplicationMarker> api = WithDashboard();
        using HttpClient client = CreateClient(api);

        using HttpResponseMessage page = await client.GetAsync("/hangfire");
        string script = await client.GetStringAsync(ScriptAddress().Match(await page.Content.ReadAsStringAsync()).Groups[1].Value);
        Match style = ChartStyle().Match(script);

        Assert.True(style.Success, "The script of the dashboard contains no style of Chart.js.");
        string css = JsonSerializer.Deserialize<string>('"' + style.Groups[1].Value + '"')!;
        string hash = Convert.ToBase64String(SHA256.HashData(Encoding.UTF8.GetBytes("/* Chart.js */\n" + css)));
        Assert.Contains($"'sha256-{hash}'", page.Headers.GetValues("Content-Security-Policy").Single(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Actions_Should_NeedTheTokenOfTheDashboard()
    {
        using WebApplicationFactory<ApiWebApplicationMarker> api = WithDashboard();
        using HttpClient client = CreateClient(api);
        string jobId = ScheduleJob(api);

        // Another website can make the browser send the password, but it cannot read the token of the dashboard.
        using (HttpResponseMessage forged = await client.PostAsync("/hangfire/jobs/scheduled/delete", Form(jobId)))
        {
            Assert.Equal(HttpStatusCode.Forbidden, forged.StatusCode);
            Assert.Equal(ScheduledState.StateName, StateOf(api, jobId));
        }

        using HttpResponseMessage response = await client.SendAsync(await WithTokenAsync(client, jobId));

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.Equal(DeletedState.StateName, StateOf(api, jobId));
    }

    [Fact]
    public async Task Actions_Should_BeImpossible_When_DashboardIsReadOnly()
    {
        using WebApplicationFactory<ApiWebApplicationMarker> api = WithDashboard(("HangfireDashboard:ReadOnly", "true"));
        using HttpClient client = CreateClient(api);
        string jobId = ScheduleJob(api);

        using HttpResponseMessage response = await client.SendAsync(await WithTokenAsync(client, jobId));

        Assert.NotEqual(HttpStatusCode.NoContent, response.StatusCode);
        Assert.Equal(ScheduledState.StateName, StateOf(api, jobId));
    }

    [Fact]
    public async Task Dashboard_Should_LimitRequestsPerMinute()
    {
        using WebApplicationFactory<ApiWebApplicationMarker> api = WithDashboard(("RateLimiting:Enabled", "true"));
        // Wrong passwords count, too. Otherwise, the limit would not slow down guessing.
        using HttpClient client = CreateClient(api, "admin", "wrong-password-for-tests");

        int answered = 0;
        HttpResponseMessage response = await client.GetAsync("/hangfire");
        while (response.StatusCode != HttpStatusCode.TooManyRequests && answered <= 120)
        {
            answered++;
            response.Dispose();
            response = await client.GetAsync("/hangfire");
        }

        using (response)
        {
            Assert.Equal(120, answered);
            Assert.Equal(HttpStatusCode.TooManyRequests, response.StatusCode);
        }
    }

    private WebApplicationFactory<ApiWebApplicationMarker> WithDashboard(params (string Key, string Value)[] settings) =>
        fixture.Factory.WithWebHostBuilder(builder =>
        {
            builder.UseSetting("HangfireDashboard:Password", PASSWORD);
            foreach ((string key, string value) in settings)
                builder.UseSetting(key, value);
        });

    private static HttpClient CreateClient(WebApplicationFactory<ApiWebApplicationMarker> api, string userName = "admin", string password = PASSWORD)
    {
        HttpClient client = api.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(
            "Basic", Convert.ToBase64String(Encoding.UTF8.GetBytes($"{userName}:{password}")));
        return client;
    }

    private static string ScheduleJob(WebApplicationFactory<ApiWebApplicationMarker> api) =>
        api.Services.GetRequiredService<IBackgroundJobClient>().Schedule(() => DashboardTestJob.DoNothing(), TimeSpan.FromDays(1));

    private static string? StateOf(WebApplicationFactory<ApiWebApplicationMarker> api, string jobId)
    {
        using IStorageConnection connection = api.Services.GetRequiredService<JobStorage>().GetConnection();
        return connection.GetStateData(jobId)?.Name;
    }

    private static FormUrlEncodedContent Form(string jobId) => new([new KeyValuePair<string, string>("jobs[]", jobId)]);

    /// <summary>
    /// Like the dashboard itself: reads the token from the page and sends it in a header.
    /// </summary>
    private static async Task<HttpRequestMessage> WithTokenAsync(HttpClient client, string jobId)
    {
        string page = await client.GetStringAsync("/hangfire/jobs/scheduled");
        Match header = AntiforgeryHeader().Match(page);
        Match token = AntiforgeryToken().Match(page);
        Assert.True(header.Success && token.Success, "The page contains no token.");

        HttpRequestMessage request = new(HttpMethod.Post, "/hangfire/jobs/scheduled/delete") { Content = Form(jobId) };
        request.Headers.Add(WebUtility.HtmlDecode(header.Groups[1].Value), WebUtility.HtmlDecode(token.Groups[1].Value));
        return request;
    }

    [GeneratedRegex("<script src=\"(/hangfire/js[^\"]+)\"")]
    private static partial Regex ScriptAddress();

    [GeneratedRegex("default:\"(@keyframes chartjs-render-animation[^\"]*)\"")]
    private static partial Regex ChartStyle();

    [GeneratedRegex("<meta name=\"csrf-header\" content=\"([^\"]+)\"")]
    private static partial Regex AntiforgeryHeader();

    [GeneratedRegex("<meta name=\"csrf-token\" content=\"([^\"]+)\"")]
    private static partial Regex AntiforgeryToken();
}

/// <summary>
/// A job for the tests. No server runs it, because it waits for a day.
/// </summary>
public static class DashboardTestJob
{
    public static void DoNothing()
    {
    }
}

using System.Net;
using System.Reflection;
using System.Text.RegularExpressions;
using Hermes.WebFrontend.Middleware;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Mvc.Testing;
using Xunit;

namespace Hermes.WebFrontend.Client.Tests.WebHost;

/// <summary>
/// Tests what the real web host returns when a page is opened directly, for example via a link in a mail or by reloading it.
/// </summary>
public sealed class WebHostPageTests(WebApplicationFactory<SecurityHeadersMiddleware> factory)
    : IClassFixture<WebApplicationFactory<SecurityHeadersMiddleware>>
{
    private static readonly WebApplicationFactoryClientOptions _clientOptions = new()
    {
        BaseAddress = new Uri("https://localhost"),
        AllowAutoRedirect = false
    };

    /// <summary>
    /// All pages of the app, found by their route, so new pages are included automatically.
    /// "/not-found" is excluded, because its route currently exists twice (F10).
    /// </summary>
    public static TheoryData<string> AllPages => [.. GetRoutes(onlyProtected: false).Where(route => route != "/not-found")];

    private static IEnumerable<string> GetRoutes(bool onlyProtected) =>
        typeof(_Imports).Assembly.GetTypes()
            .Where(page => !onlyProtected || page.IsDefined(typeof(AuthorizeAttribute)))
            .SelectMany(page => page.GetCustomAttributes<RouteAttribute>())
            .Select(route => route.Template);

    /// <summary>
    /// Tests that every page loads the app. Protected pages used to return an empty response (F20), because the server
    /// cannot know who is signed in: the tokens only exist in the browser.
    /// </summary>
    [Theory]
    [MemberData(nameof(AllPages))]
    public async Task Opening_a_page_directly_loads_the_app(string path)
    {
        // Arrange
        using HttpClient client = factory.CreateClient(_clientOptions);

        // Act
        using HttpResponseMessage response = await client.GetAsync(path);
        string html = await response.Content.ReadAsStringAsync();

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains("<script src=\"_framework/blazor.web.", html);
    }

    /// <summary>
    /// Tests that the pages linked in mails exist and are protected, so the test above covers the case that was broken.
    /// </summary>
    [Theory]
    [InlineData("/news-settings")]
    [InlineData("/user-settings")]
    public void Pages_linked_in_mails_exist_and_are_protected(string path) =>
        Assert.Contains(path, GetRoutes(onlyProtected: true));

    /// <summary>
    /// Tests that the page registers the service worker with the version of the offline page (F1). The version contains
    /// the file's hash, so it changes whenever the offline page changes. Also tests that the needed files are served.
    /// </summary>
    [Fact]
    public async Task Service_worker_is_registered_with_the_version_of_the_offline_page()
    {
        // Arrange
        using HttpClient client = factory.CreateClient(_clientOptions);

        // Act
        string html = await client.GetStringAsync("/login");
        Match registration = Regex.Match(html, """<script src="(hermes-pwa\.[^"]+)" data-version="offline\.\w{10}\.html">""");
        Assert.True(registration.Success, html);
        using HttpResponseMessage script = await client.GetAsync("/" + registration.Groups[1].Value);
        using HttpResponseMessage worker = await client.GetAsync("/service-worker.js?v=1");
        using HttpResponseMessage offlinePage = await client.GetAsync("/offline.html");

        // Assert
        Assert.Equal("text/javascript", script.Content.Headers.ContentType?.MediaType);
        Assert.Equal("text/javascript", worker.Content.Headers.ContentType?.MediaType);
        Assert.Contains("<h1>Keine Verbindung</h1>", await offlinePage.Content.ReadAsStringAsync());
    }
}

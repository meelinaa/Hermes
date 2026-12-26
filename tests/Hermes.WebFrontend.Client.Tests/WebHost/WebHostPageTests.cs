namespace Hermes.WebFrontend.Client.Tests.WebHost;

/// <summary>
/// Tests what the real web host returns when a page is opened directly, for example via a link in a mail or by reloading it.
/// </summary>
public sealed class WebHostPageTests(WebApplicationFactory<SecurityHeadersMiddleware> factory)
    : IClassFixture<WebApplicationFactory<SecurityHeadersMiddleware>>
{
    private const string DETAILS = "Secret details";

    private static readonly WebApplicationFactoryClientOptions _clientOptions = new()
    {
        BaseAddress = new Uri("https://localhost"),
        AllowAutoRedirect = false
    };

    /// <summary>All pages of the app, found by their route, so new pages are included automatically. All IDs are 1.</summary>
    public static TheoryData<string> AllPages => [.. GetRoutes(onlyProtected: false)];

    internal static IEnumerable<string> GetRoutes(bool onlyProtected) =>
        typeof(_Imports).Assembly.GetTypes()
            .Where(page => !onlyProtected || page.IsDefined(typeof(AuthorizeAttribute)))
            .SelectMany(page => page.GetCustomAttributes<RouteAttribute>())
            .Select(route => Regex.Replace(route.Template, "{[^}]+}", "1"));

    /// <summary>
    /// Tests that every page loads the app and has a title until the app has started (F28). Protected pages used to return an
    /// empty response (F20), because the server cannot know who is signed in: the tokens only exist in the browser.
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
        Assert.Contains("<html lang=\"de\">", html);
        Assert.Contains("<title>Hermes</title>", html);
    }

    /// <summary>
    /// Tests that the page is in the language of the browser, until the visitor chooses another one with the button. Then,
    /// the app also starts in the language of the page.
    /// </summary>
    [Theory]
    [InlineData("en-US,en;q=0.9,de;q=0.8", null, "en", "Loading Hermes…")]
    [InlineData("de-AT,en;q=0.8", null, "de", "Hermes wird geladen …")]
    [InlineData("da-DK,fr;q=0.9", null, "de", "Hermes wird geladen …")]
    [InlineData("de-DE", "c%3Den%7Cuic%3Den", "en", "Loading Hermes…")]
    [InlineData("en-GB", "c%3Dde%7Cuic%3Dde", "de", "Hermes wird geladen …")]
    [InlineData("en-GB", "c%3Dfr%7Cuic%3Dfr", "en", "Loading Hermes…")]
    public async Task Page_is_in_the_chosen_language_or_the_one_of_the_browser(string browserLanguages, string? chosen, string language, string text)
    {
        // Arrange
        using HttpClient client = factory.CreateClient(_clientOptions);
        client.DefaultRequestHeaders.Add("Accept-Language", browserLanguages);
        if (chosen is not null)
            client.DefaultRequestHeaders.Add("Cookie", $".AspNetCore.Culture={chosen}");

        // Act
        string html = await client.GetStringAsync("/login");

        // Assert
        Assert.Contains($"<html lang=\"{language}\">", html);
        Assert.Contains($"<p>{text}</p>", WebUtility.HtmlDecode(html));
    }

    /// <summary>
    /// Tests that unknown addresses return 404 with the app, which then shows its own page (F10). They used to cause an
    /// error, because the server had another page with the same route. The second address is used by browser tools.
    /// </summary>
    [Theory]
    [InlineData("/unknown")]
    [InlineData("/.well-known/appspecific/com.chrome.devtools.json")]
    public async Task Unknown_addresses_return_404_with_the_app(string path)
    {
        // Arrange
        using HttpClient client = factory.CreateClient(_clientOptions);

        // Act
        using HttpResponseMessage response = await client.GetAsync(path);

        // Assert
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Contains("<script src=\"_framework/blazor.web.", await response.Content.ReadAsStringAsync());
    }

    /// <summary>
    /// Tests that visitors see a page without any details after an unexpected error, and that requests of the app also
    /// return 500 (F19). The page used to be a Blazor component, which caused another error. So visitors saw an empty
    /// page. DELETE requests returned 405, because the component only supported GET and POST.
    /// </summary>
    [Theory]
    [InlineData("GET", "/unknown")]
    [InlineData("DELETE", "/session")]
    public async Task Unexpected_errors_show_the_error_page(string method, string path)
    {
        // Arrange: both requests fail. In development, the website shows the details.
        Mock<IHttpClientFactory> clients = new();
        clients.Setup(factory => factory.CreateClient(It.IsAny<string>())).Throws(new InvalidOperationException(DETAILS));
        using WebApplicationFactory<SecurityHeadersMiddleware> website = factory.WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment(Environments.Production);
            builder.ConfigureTestServices(services => services
                .AddSingleton<IStartupFilter, UnknownAddressesFail>()
                .AddSingleton(clients.Object));
        });
        using HttpClient client = website.CreateClient(_clientOptions);
        using HttpRequestMessage request = new(new HttpMethod(method), path);
        request.Headers.Add(AppHeader.NAME, AppHeader.VALUE);
        request.Headers.Add("Cookie", "__Host-Http-hermes-access=expired; __Host-Http-hermes-refresh=token");

        // Act
        using HttpResponseMessage response = await client.SendAsync(request);
        string html = await response.Content.ReadAsStringAsync();

        // Assert
        Assert.Equal(
            (HttpStatusCode.InternalServerError, "text/html; charset=utf-8"),
            (response.StatusCode, response.Content.Headers.ContentType?.ToString()));
        Assert.Contains("<h1>Das hat nicht geklappt</h1>", html);
        Assert.DoesNotContain(DETAILS, html);
        Assert.True(response.Headers.Contains("Content-Security-Policy"));
    }

    private sealed class UnknownAddressesFail : IStartupFilter
    {
        public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app =>
        {
            next(app);
            app.Run(_ => throw new InvalidOperationException(DETAILS));
        };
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
    /// Tests that the page for a new password exists and works without signing in, because the user cannot sign in. The mail
    /// links to it (<c>WebsitePathConstants.RESET_PASSWORD</c>).
    /// </summary>
    [Fact]
    public void Page_for_new_password_linked_in_mails_is_public()
    {
        Assert.Contains("/reset-password", GetRoutes(onlyProtected: false));
        Assert.DoesNotContain("/reset-password", GetRoutes(onlyProtected: true));
    }

    /// <summary>
    /// Tests that all files of the page exist. The styles of the app's components are in a generated file, which is only
    /// included by another generated file.
    /// </summary>
    [Fact]
    public async Task All_files_of_the_page_exist()
    {
        // Arrange
        using HttpClient client = factory.CreateClient(_clientOptions);

        // Act
        string html = await client.GetStringAsync("/login");
        List<string> files = [.. Regex.Matches(html, """<(?:link|script)\s[^>]*(?:href|src)="([^"]+)""").Select(match => match.Groups[1].Value)];
        string styles = await client.GetStringAsync(Assert.Single(files, file => file.Contains(".styles.")));
        string componentStyles = Assert.Single(Regex.Matches(styles, "@import '([^']+)'")).Groups[1].Value;

        // Assert
        Assert.Contains("_framework/blazor.web.", string.Join(' ', files));
        foreach (string file in files.Append(componentStyles))
        {
            using HttpResponseMessage response = await client.GetAsync(file);
            Assert.True(response.IsSuccessStatusCode, $"{file}: {response.StatusCode}");
        }

        Assert.Contains(".hermes-top-nav", await client.GetStringAsync(componentStyles));
    }

    /// <summary>
    /// Tests that the page loads its font from the website itself (F2). The Content-Security-Policy blocks other websites,
    /// and Google would see the IP address of every visitor. The preloaded file must be the one from the stylesheet, or the
    /// browser would load it twice.
    /// </summary>
    [Fact]
    public async Task Page_loads_everything_from_the_website_itself()
    {
        // Arrange
        using HttpClient client = factory.CreateClient(_clientOptions);

        // Act
        string html = await client.GetStringAsync("/login");
        string stylesheetPath = Regex.Match(html, """<link rel="stylesheet" href="(css/swiss-tokens[^"]+)""").Groups[1].Value;
        string stylesheet = await client.GetStringAsync("/" + stylesheetPath);
        string[] fonts = [.. Regex.Matches(stylesheet, @"url\(""(.+?)""\)").Select(match => new Uri(new Uri("https://localhost/" + stylesheetPath), match.Groups[1].Value).PathAndQuery)];

        // Assert
        Assert.DoesNotMatch("""(href|src)="(https?:)?//""", html);
        Assert.Equal(2, fonts.Length);
        foreach (string font in fonts)
        {
            using HttpResponseMessage response = await client.GetAsync(font);
            Assert.Equal((HttpStatusCode.OK, "font/woff2"), (response.StatusCode, response.Content.Headers.ContentType?.MediaType));
            Assert.Equal("wOF2"u8.ToArray(), (await response.Content.ReadAsByteArrayAsync())[..4]);
        }

        Assert.Equal(
            fonts[0],
            "/" + Regex.Match(html, """<link rel="preload" href="([^"]+)" as="font" type="font/woff2" crossorigin""").Groups[1].Value);
        Assert.Contains("SIL OPEN FONT LICENSE", await client.GetStringAsync("/fonts/inter/LICENSE.txt"), StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Tests that the icons of the installed app exist and really have the sizes from the manifest (F24). Otherwise, browsers
    /// do not use them. There must be one for each purpose, because systems cut "maskable" icons into different shapes.
    /// </summary>
    [Fact]
    public async Task Icons_have_the_sizes_from_the_manifest()
    {
        // Arrange
        using HttpClient client = factory.CreateClient(_clientOptions);

        // Act
        using JsonDocument manifest = JsonDocument.Parse(await client.GetStringAsync("/manifest.json"));
        List<(string? Purpose, string? Size, string RealSize)> icons = [];
        foreach (JsonElement icon in manifest.RootElement.GetProperty("icons").EnumerateArray())
        {
            // PNG files start with their width and height, after 16 other bytes.
            byte[] file = await client.GetByteArrayAsync("/" + icon.GetProperty("src").GetString());
            int width = BinaryPrimitives.ReadInt32BigEndian(file.AsSpan(16));
            int height = BinaryPrimitives.ReadInt32BigEndian(file.AsSpan(20));
            icons.Add((icon.GetProperty("purpose").GetString(), icon.GetProperty("sizes").GetString(), $"{width}x{height}"));
        }

        // Assert
        Assert.Equal(
            [("any", "192x192", "192x192"), ("any", "512x512", "512x512"), ("maskable", "512x512", "512x512")],
            icons);
    }

    /// <summary>
    /// Tests that the Content-Security-Policy only allows the page's own scripts, without eval. The import map is the only
    /// inline script. It needs a nonce, and without it the browser would load dotnet.js twice (F23). A nonce only works for
    /// one response, so attackers cannot use it for their own scripts.
    /// </summary>
    [Fact]
    public async Task Content_security_policy_only_allows_own_scripts_and_the_import_map()
    {
        // Arrange
        using HttpClient client = factory.CreateClient(_clientOptions);

        // Act
        List<string> nonces = [];
        for (int i = 0; i < 2; i++)
        {
            using HttpResponseMessage response = await client.GetAsync("/login");
            string html = await response.Content.ReadAsStringAsync();
            string policy = Assert.Single(response.Headers.GetValues("Content-Security-Policy"));
            Match scriptSource = Regex.Match(policy, "script-src 'self' 'wasm-unsafe-eval' 'nonce-([A-Za-z0-9+/]{43}=)'(;|$)");
            Assert.True(scriptSource.Success, policy);
            nonces.Add(scriptSource.Groups[1].Value);

            // Assert 1: the import map has this nonce and is the only inline script
            Match inlineScript = Assert.Single(Regex.Matches(html, @"<script(?![^>]*\ssrc=)[^>]*>"));
            Assert.Contains("type=\"importmap\"", inlineScript.Value);
            Assert.Equal(nonces[^1], WebUtility.HtmlDecode(Regex.Match(inlineScript.Value, "nonce=\"([^\"]+)\"").Groups[1].Value));
        }

        // Assert 2
        Assert.NotEqual(nonces[0], nonces[1]);
    }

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

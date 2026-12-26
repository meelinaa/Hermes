namespace Hermes.IntegrationTests.News;

/// <summary>
/// Verifies with the real API and MySQL that searches, subscriptions, and newsletters only use filters that NewsAPI supports
/// (M13). Only the network access of the news API client is replaced.
/// </summary>
[Trait("Integration", "Docker")]
[Collection(nameof(HermesIntegrationCollection))]
public sealed class NewsFilterIntegrationTests(MySqlApiFixture fixture) : IAsyncLifetime
{
    private const string KEYWORD_REQUIRED = "https://hermes.dev/problems/news-keyword-required";
    private const string UNSUPPORTED_FILTER = "https://hermes.dev/problems/unsupported-news-filter";

    private readonly FakeNewsApi _newsApi = new();
    private WebApplicationFactory<ApiWebApplicationMarker> _api = null!;
    private HttpClient _client = null!;
    private int _userId;

    public async Task InitializeAsync()
    {
        _api = fixture.Factory.WithWebHostBuilder(builder =>
        {
            builder.UseSetting("NewsApi:Key", "test-key");
            builder.ConfigureTestServices(services =>
                services.AddHttpClient(nameof(NewsApiClient)).ConfigurePrimaryHttpMessageHandler(() => _newsApi));
        });

        _client = _api.CreateClient();
        (_userId, string email) = await AuthIntegrationFlows.RegisterUserAsync(_client);
        await fixture.MarkEmailVerifiedAsync(_userId);
        string token = await AuthIntegrationFlows.LoginAndGetAccessAsync(_client, email, AuthIntegrationFlows.DEFAULT_PASSWORD);
        _client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

        await using HermesDbContext db = CreateDbContext();
        await db.NewsApiUsage.ExecuteDeleteAsync();
    }

    public async Task DisposeAsync()
    {
        _client.Dispose();
        await _api.DisposeAsync();
        _newsApi.Dispose();
    }

    /// <summary>
    /// Tests that a search for Germany looks for German articles. NewsAPI only finds headlines for the US, so a search for
    /// headlines from Germany would never find anything. The API key must only be in the header, because URLs can end up in
    /// logs (L14).
    /// </summary>
    [Fact]
    public async Task Preview_Should_SearchInGerman_When_CountryIsGermany()
    {
        // Act
        using HttpResponseMessage response = await SearchAsync(new { keywords = "künstliche Intelligenz, Klima", countries = new[] { "Germany" } });

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("/v2/everything", _newsApi.LastUrl?.AbsolutePath);
        Assert.Equal(
            "q=\"künstliche Intelligenz\" OR Klima&language=de&sortBy=publishedAt&pageSize=30",
            Uri.UnescapeDataString(_newsApi.LastUrl!.Query.TrimStart('?')));
        Assert.Equal("test-key", _newsApi.LastApiKey);
    }

    /// <summary>
    /// Tests that the live feed can start with the latest news: they need nothing but a language, and do not count towards the
    /// limit of the user, because everybody shares them.
    /// </summary>
    [Fact]
    public async Task Preview_Should_FindLatestNews_When_OnlyLanguageIsSelected()
    {
        // Act
        using HttpResponseMessage response = await SearchAsync(new { languages = new[] { "German" } });

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("/v2/everything", _newsApi.LastUrl?.AbsolutePath);
        Assert.StartsWith("?domains=tagesschau.de,", Uri.UnescapeDataString(_newsApi.LastUrl!.Query));
        await using HermesDbContext db = CreateDbContext();
        Assert.DoesNotContain(await db.NewsApiUsage.Select(usage => usage.Scope).ToListAsync(), scope => scope.StartsWith("user:"));
    }

    /// <summary>
    /// Tests that a search without a keyword or with an unsupported language or country gets a problem that explains it. It
    /// must not use up a request.
    /// </summary>
    [Fact]
    public async Task Preview_Should_Return400WithoutRequest_When_NewsApiCannotAnswer()
    {
        (object Filters, string Problem)[] searches =
        [
            (new { }, KEYWORD_REQUIRED),
            (new { keywords = " ,; " }, KEYWORD_REQUIRED),
            (new { languages = new[] { "French" } }, KEYWORD_REQUIRED),
            (new { categories = new[] { "Technology" }, countries = new[] { "Germany" } }, KEYWORD_REQUIRED),
            (new { keywords = "energie", countries = new[] { "Japan" } }, UNSUPPORTED_FILTER),
            (new { keywords = "energie", languages = new[] { "Polish" } }, UNSUPPORTED_FILTER),
        ];

        foreach ((object filters, string problem) in searches)
        {
            using HttpResponseMessage response = await SearchAsync(filters);
            await AssertBadRequestAsync(response, problem);
        }

        Assert.Equal(0, _newsApi.RequestCount);
        Assert.Equal(0, await CountUsageAsync());
    }

    /// <summary>
    /// Tests that an active subscription needs filters that can find something, both when it is created and when it is
    /// changed. Otherwise, its owner would never get a newsletter and not know why. A paused subscription can be saved
    /// anyway, so an older one can still be turned off.
    /// </summary>
    [Fact]
    public async Task Subscription_Should_OnlyBeActive_When_NewsApiSupportsItsFilters()
    {
        // Act & Assert 1: create
        foreach (string[]? keywords in new[] { null, Array.Empty<string>() })
        {
            using HttpResponseMessage rejected = await CreateSubscriptionAsync(keywords, isEnabled: true);
            await AssertBadRequestAsync(rejected, KEYWORD_REQUIRED);
        }

        using HttpResponseMessage paused = await CreateSubscriptionAsync(keywords: null, isEnabled: false);
        Assert.Equal(HttpStatusCode.Created, paused.StatusCode);
        int id = (await paused.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("subscriptionId").GetInt32();

        // Act & Assert 2: change
        using HttpResponseMessage activatedWithoutKeyword = await UpdateSubscriptionAsync(id, keywords: null, isEnabled: true);
        await AssertBadRequestAsync(activatedWithoutKeyword, KEYWORD_REQUIRED);
        using HttpResponseMessage pausedAgain = await UpdateSubscriptionAsync(id, keywords: null, isEnabled: false);
        Assert.Equal(HttpStatusCode.NoContent, pausedAgain.StatusCode);
        using HttpResponseMessage activated = await UpdateSubscriptionAsync(id, ["energie"], isEnabled: true);
        Assert.Equal(HttpStatusCode.NoContent, activated.StatusCode);
    }

    /// <summary>
    /// Tests that newsletters use the same search as the live feed. Older subscriptions that NewsAPI cannot answer must not
    /// use up a request each time.
    /// </summary>
    [Fact]
    public async Task Newsletter_Should_OnlySendRequest_When_NewsApiSupportsItsFilters()
    {
        // Act & Assert 1: only a language without the latest news
        Assert.Empty(await FetchNewsletterArticlesAsync(keywords: null, [Language.French], countries: null));
        Assert.Equal(0, _newsApi.RequestCount);
        Assert.Equal(0, await CountUsageAsync());

        // Act & Assert 2: a keyword and a country
        Assert.Single(await FetchNewsletterArticlesAsync(["Deutsche Bahn"], languages: null, [Country.Austria]));
        Assert.Equal("/v2/everything", _newsApi.LastUrl?.AbsolutePath);
        Assert.StartsWith("?q=\"Deutsche Bahn\"&language=de&", Uri.UnescapeDataString(_newsApi.LastUrl!.Query));
        Assert.Equal(1, await CountUsageAsync());

        // Act & Assert 3: the latest news
        Assert.Single(await FetchNewsletterArticlesAsync(keywords: null, [Language.English], countries: null));
        Assert.Equal("/v2/top-headlines?country=us&pageSize=30", _newsApi.LastUrl?.PathAndQuery);
    }

    private Task<HttpResponseMessage> SearchAsync(object filters) => _client.PostAsJsonAsync("/api/v1/news/preview", filters);

    private Task<HttpResponseMessage> CreateSubscriptionAsync(string[]? keywords, bool isEnabled) =>
        _client.PostAsJsonAsync($"/api/v1/users/{_userId}/newsletter-subscriptions", CreatePayload(keywords, isEnabled));

    private Task<HttpResponseMessage> UpdateSubscriptionAsync(int id, string[]? keywords, bool isEnabled) =>
        _client.PutAsJsonAsync($"/api/v1/users/{_userId}/newsletter-subscriptions/{id}", CreatePayload(keywords, isEnabled, id));

    private static object CreatePayload(string[]? keywords, bool isEnabled, int id = 0) => new
    {
        id,
        keywords,
        languages = new[] { "French" },
        sendOnWeekdays = new[] { "Monday" },
        sendAtTimes = new[] { "09:00:00" },
        isEnabled,
    };

    private static async Task AssertBadRequestAsync(HttpResponseMessage response, string type)
    {
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(type, (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("type").GetString());
    }

    /// <summary>
    /// Fetches articles like the worker does for a newsletter. The worker tests check this with the real worker.
    /// </summary>
    private async Task<IReadOnlyList<NewsArticle>> FetchNewsletterArticlesAsync(
        List<string>? keywords, List<Language>? languages, List<Country>? countries)
    {
        NewsletterSubscription subscription = NewsletterSubscription.CreateForUser(new UserId(_userId));
        subscription.UpdateFilters(keywords, null, languages, countries);
        await using AsyncServiceScope scope = _api.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<IArticleFetchingService>().FetchArticlesForSubscriptionAsync(subscription);
    }

    private async Task<int> CountUsageAsync()
    {
        await using HermesDbContext db = CreateDbContext();
        return await db.NewsApiUsage.CountAsync();
    }

    private HermesDbContext CreateDbContext() =>
        new(new DbContextOptionsBuilder<HermesDbContext>()
            .UseMySql(fixture.ConnectionString, HermesMySqlServerVersionConstants.PinnedMysql84)
            .Options);
}

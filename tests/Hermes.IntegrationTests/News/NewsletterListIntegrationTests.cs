using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Hermes.Application.DTOs.NewsletterSubscription;
using Hermes.Application.Options.Common;
using Hermes.Domain.Enums;
using Hermes.IntegrationTests.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using MySqlConnector;

namespace Hermes.IntegrationTests.News;

/// <summary>
/// Verifies search, category filter, sorting, and paging of the subscription list on MySQL (M12). The in-memory provider
/// cannot find errors here, because it does not translate the queries to SQL.
/// </summary>
[Trait("Integration", "Docker")]
[Collection(nameof(HermesIntegrationCollection))]
public sealed class NewsletterListIntegrationTests(MySqlApiFixture fixture) : IAsyncLifetime
{
    private static readonly JsonSerializerOptions _jsonWeb = new(JsonSerializerDefaults.Web) { Converters = { new JsonStringEnumConverter() } };

    private readonly HttpClient _client = fixture.Factory.CreateClient();
    private int _userId;
    private string _accessToken = string.Empty;

    public async Task InitializeAsync() => (_userId, _accessToken) = await RegisterAsync();

    public Task DisposeAsync()
    {
        _client.Dispose();
        return Task.CompletedTask;
    }

    /// <summary>
    /// Tests the search: it finds parts of a keyword and ignores case, also for umlauts. All other characters are taken literally,
    /// including SQL wildcards, quotes, backslashes, and the JSON syntax used to store the keywords.
    /// </summary>
    [Theory]
    [InlineData("künstliche", "ai")]
    [InlineData("KÜNSTLICHE INTELL", "ai")]
    [InlineData("robotik", "ai")]
    [InlineData("  Robotik  ", "ai")]
    [InlineData("österreich", "places")]
    [InlineData("SÃO PAULO", "places")]
    [InlineData("GROẞ", "places")]
    [InlineData("straße", "places")]
    [InlineData("🚀", "space")]
    [InlineData("c#", "symbols")]
    [InlineData("100%", "symbols")]
    [InlineData("%", "symbols")]
    [InlineData("snake_case", "symbols")]
    [InlineData("_", "symbols")]
    [InlineData(@"\", "symbols")]
    [InlineData("!", "symbols")]
    [InlineData("\"", "symbols")]
    [InlineData("'", "symbols")]
    [InlineData("i", "ai, places, symbols")]
    [InlineData("kunst")]
    [InlineData("🎉")]
    [InlineData("Intelligenz Robotik")]
    [InlineData("\",\"")]
    [InlineData("[")]
    [InlineData("u00FC")]
    [InlineData("' OR 1=1 -- ")]
    public async Task List_Should_FilterBySearch_OnMySql(string search, string expectedNames = "")
    {
        // Arrange
        Dictionary<string, int> ids = new()
        {
            ["ai"] = await CreateAsync(["Künstliche Intelligenz", "Robotik"]),
            ["places"] = await CreateAsync(["Österreich", "São Paulo", "GROẞE STRAßE"]),
            ["space"] = await CreateAsync(["🚀 Raumfahrt"]),
            ["symbols"] = await CreateAsync(["C#", "100% Gewinn", "snake_case", @"back\slash", "\"quoted\"", "it's", "wow!"]),
            ["none"] = await CreateAsync(keywords: null)
        };

        // Act
        PagedNewsletterSubscriptionListResponseDto result = await ListAsync($"q={Uri.EscapeDataString(search)}");

        // Assert
        string[] expected = expectedNames.Split(", ", StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal(expected.Select(name => ids[name]), result.Items.Select(item => item.Id));
        Assert.Equal(expected.Length, result.TotalCount);
    }

    /// <summary>
    /// Tests the category filter. The frontend sends the category as a number, other clients may send its name.
    /// Subscriptions without a category are not included.
    /// </summary>
    [Theory]
    [InlineData("Technology")]
    [InlineData("technology")]
    [InlineData(null)]
    public async Task List_Should_FilterByCategory_OnMySql(string? categoryName)
    {
        // Arrange
        int both = await CreateAsync(["a"], [NewsCategory.Science, NewsCategory.Technology]);
        int one = await CreateAsync(["b"], [NewsCategory.Technology]);
        await CreateAsync(["Technology"], [NewsCategory.Science]);
        await CreateAsync(["c"], []);
        await CreateAsync(["d"], category: null);

        // Act
        string category = categoryName ?? ((int)NewsCategory.Technology).ToString();
        PagedNewsletterSubscriptionListResponseDto result = await ListAsync($"category={category}");

        // Assert
        Assert.Equal([both, one], result.Items.Select(item => item.Id));
        Assert.Equal(2, result.TotalCount);
    }

    /// <summary>
    /// Tests that search and category must both match, and subscriptions of other users are never included.
    /// </summary>
    [Fact]
    public async Task List_Should_CombineFilters_AndOnlyReturnOwnSubscriptions()
    {
        // Arrange
        int expected = await CreateAsync(["Robotik"], [NewsCategory.Technology]);
        await CreateAsync(["Robotik"], [NewsCategory.Science]);
        await CreateAsync(["Biologie"], [NewsCategory.Technology]);
        (int otherUserId, string otherAccessToken) = await RegisterAsync();
        await CreateAsync(["Robotik"], [NewsCategory.Technology], otherUserId, otherAccessToken);

        // Act
        PagedNewsletterSubscriptionListResponseDto result = await ListAsync("q=robotik&category=Technology");

        // Assert
        Assert.Equal([expected], result.Items.Select(item => item.Id));
        Assert.Equal(1, result.TotalCount);
    }

    /// <summary>
    /// Tests that old rows with an empty value instead of JSON do not break the filters. MySQL would reject them as invalid JSON.
    /// </summary>
    [Fact]
    public async Task List_Should_IgnoreEmptyColumns_When_Filtering()
    {
        // Arrange
        int expected = await CreateAsync(["Robotik"], [NewsCategory.Technology]);
        int empty = await CreateAsync(["Robotik"], [NewsCategory.Technology]);
        await using (MySqlConnection connection = new(fixture.ConnectionString))
        {
            await connection.OpenAsync();
            await using MySqlCommand command = connection.CreateCommand();
            command.CommandText = "UPDATE news SET Keywords = '', Category = '' WHERE Id = @id";
            command.Parameters.AddWithValue("@id", empty);
            Assert.Equal(1, await command.ExecuteNonQueryAsync());
        }

        // Act & Assert
        Assert.Equal([expected], (await ListAsync("q=robotik")).Items.Select(item => item.Id));
        Assert.Equal([expected], (await ListAsync("category=Technology")).Items.Select(item => item.Id));
        Assert.Equal([expected, empty], (await ListAsync("sort=id")).Items.Select(item => item.Id));
    }

    /// <summary>
    /// Tests page-based paging together with a filter, in both sort directions and beyond the last page. A very high page
    /// number used to result in a negative offset and status 500.
    /// </summary>
    [Fact]
    public async Task List_Should_PageAndSortFilteredResults()
    {
        // Arrange
        List<int> matching = [];
        for (int i = 0; i < 5; i++)
        {
            matching.Add(await CreateAsync([$"Robotik {i}"]));
            if (i < 3)
                await CreateAsync(["Biologie"]);
        }

        // Act
        PagedNewsletterSubscriptionListResponseDto first = await ListAsync("q=robotik&pageSize=2&page=1&sort=id");
        PagedNewsletterSubscriptionListResponseDto last = await ListAsync("q=robotik&pageSize=2&page=3&sort=id");
        PagedNewsletterSubscriptionListResponseDto descending = await ListAsync("q=robotik&pageSize=2&page=1&sort=-id");
        PagedNewsletterSubscriptionListResponseDto beyond = await ListAsync("q=robotik&pageSize=2&page=4&sort=id");
        PagedNewsletterSubscriptionListResponseDto farBeyond = await ListAsync($"q=robotik&pageSize=20&page={int.MaxValue}");

        // Assert
        Assert.Equal(matching[..2], first.Items.Select(item => item.Id));
        Assert.Equal((5, 3, true), (first.TotalCount, first.TotalPages, first.HasNextPage));
        Assert.Equal(matching[4..], last.Items.Select(item => item.Id));
        Assert.False(last.HasNextPage);
        Assert.Equal([matching[4], matching[3]], descending.Items.Select(item => item.Id));
        Assert.All([beyond, farBeyond], page =>
        {
            Assert.Empty(page.Items);
            Assert.Equal((5, false), (page.TotalCount, page.HasNextPage));
        });
    }

    /// <summary>
    /// Tests that following the cursor returns every matching subscription exactly once.
    /// </summary>
    [Theory]
    [InlineData("")]
    [InlineData("q=robotik&")]
    public async Task List_Should_PageWithAfterIdCursor_WithoutDuplicates(string filter)
    {
        // Arrange
        List<int> expected = [];
        for (int i = 0; i < 5; i++)
        {
            expected.Add(await CreateAsync([$"Robotik {i}"]));
            int other = await CreateAsync(["Biologie"]);
            if (filter.Length == 0)
                expected.Add(other);
        }

        // Act
        List<int> found = [];
        int? afterId = 0;
        while (afterId is not null)
        {
            PagedNewsletterSubscriptionListResponseDto page = await ListAsync($"{filter}pageSize=2&afterId={afterId}");
            Assert.InRange(page.Items.Count, 1, 2);
            Assert.Equal(page.HasNextPage, page.NextAfterId is not null);
            found.AddRange(page.Items.Select(item => item.Id));
            afterId = page.NextAfterId;
        }

        // Assert
        Assert.Equal(expected, found);
    }

    /// <summary>
    /// Tests that a cursor cannot be used with descending IDs, instead of silently ignoring the order.
    /// </summary>
    [Fact]
    public async Task List_Should_ReturnBadRequest_When_CursorIsUsedWithDescendingIds()
    {
        // Act
        using HttpResponseMessage response = await SendAsync(HttpMethod.Get, "?afterId=0&sort=-id", _userId, _accessToken);

        // Assert
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    /// <summary>
    /// Tests that a page size above the maximum is reduced to it instead of loading any number of rows.
    /// </summary>
    [Fact]
    public async Task List_Should_ClampPageSize_When_AboveMaximum()
    {
        // Arrange
        PaginationOptions options = fixture.Factory.Services.GetRequiredService<IOptions<PaginationOptions>>().Value;

        // Act
        PagedNewsletterSubscriptionListResponseDto result = await ListAsync($"pageSize={options.MaxPageSize + 1}");

        // Assert
        Assert.Equal(options.MaxPageSize, result.PageSize);
    }

    /// <summary>
    /// Tests that an unknown category is rejected as invalid input.
    /// </summary>
    [Theory]
    [InlineData("999")]
    [InlineData("Unknown")]
    public async Task List_Should_ReturnBadRequest_When_CategoryIsUnknown(string category)
    {
        // Act
        using HttpResponseMessage response = await SendAsync(HttpMethod.Get, $"?category={category}", _userId, _accessToken);

        // Assert
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    private async Task<(int UserId, string AccessToken)> RegisterAsync()
    {
        (int userId, string email) = await AuthIntegrationFlows.RegisterUserAsync(_client);
        return (userId, await AuthIntegrationFlows.LoginAndGetAccessAsync(_client, email, AuthIntegrationFlows.DEFAULT_PASSWORD));
    }

    /// <summary>
    /// Creates a paused subscription, which does not require a verified email address.
    /// </summary>
    private async Task<int> CreateAsync(string[]? keywords, NewsCategory[]? category = null, int? userId = null, string? accessToken = null)
    {
        using HttpResponseMessage response = await SendAsync(
            HttpMethod.Post,
            string.Empty,
            userId ?? _userId,
            accessToken ?? _accessToken,
            new { keywords, category, sendOnWeekdays = new[] { Weekdays.Monday }, sendAtTimes = new[] { "09:00:00" }, isEnabled = false });
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        using JsonDocument json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return json.RootElement.GetProperty("subscriptionId").GetInt32();
    }

    private async Task<PagedNewsletterSubscriptionListResponseDto> ListAsync(string query)
    {
        using HttpResponseMessage response = await SendAsync(HttpMethod.Get, $"?{query}", _userId, _accessToken);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return await response.Content.ReadFromJsonAsync<PagedNewsletterSubscriptionListResponseDto>(_jsonWeb)
            ?? throw new InvalidOperationException("List response is empty.");
    }

    private async Task<HttpResponseMessage> SendAsync(HttpMethod method, string query, int userId, string accessToken, object? body = null)
    {
        using HttpRequestMessage request = new(method, $"/api/v1/users/{userId}/newsletter-subscriptions{query}");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
        if (body is not null)
            request.Content = JsonContent.Create(body, options: _jsonWeb);
        return await _client.SendAsync(request);
    }
}

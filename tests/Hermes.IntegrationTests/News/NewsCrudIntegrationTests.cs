using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Hermes.Domain.Enums;
using Hermes.Domain.Services;
using MySqlConnector;
using Hermes.IntegrationTests.Infrastructure;

namespace Hermes.IntegrationTests.News;

/// <summary>
/// Contains end-to-end integration tests for newsletter subscriptions,
/// verifying CRUD operations, pagination, payload casing, and strict tenant ownership isolation.
/// </summary>
[Trait("Integration", "Docker")]
[Collection(nameof(HermesIntegrationCollection))]
public sealed class NewsCrudIntegrationTests(MySqlApiFixture fixture)
{
    private static readonly JsonSerializerOptions _jsonWeb = new(JsonSerializerDefaults.Web);

    private static object MinimalNewsCreatePayload() =>
        new
        {
            keywords = new[] { "integration-news" },
            category = new[] { (int)NewsCategory.Technology },
            languages = new[] { (int)Language.English },
            countries = new[] { (int)Country.Germany },
            sendOnWeekdays = new[] { (int)Weekdays.Monday },
            sendAtTimes = new[] { "09:00:00" },
        };

    /// <summary>
    /// Tests that the response payload for creating a newsletter subscription uses camelCase property keys.
    /// </summary>
    [Fact]
    public async Task Post_news_contract_uses_userId_and_newsId_camelCase()
    {
        using HttpClient client = fixture.Factory.CreateClient();
        (int userId, string email) = await AuthIntegrationFlows.RegisterVerifiedUserAsync(client, fixture);
        string access = await AuthIntegrationFlows.LoginAndGetAccessAsync(client, email, AuthIntegrationFlows.DEFAULT_PASSWORD);

        using HttpRequestMessage req = Authorized(HttpMethod.Post, $"/api/v1/users/{userId}/newsletter-subscriptions", access);
        req.Content = JsonContent.Create(MinimalNewsCreatePayload(), options: _jsonWeb);
        using HttpResponseMessage resp = await client.SendAsync(req);
        resp.EnsureSuccessStatusCode();
        using JsonDocument doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync());
        JsonElement root = doc.RootElement;
        Assert.True(root.TryGetProperty("userId", out JsonElement u) && userId == u.GetInt32(), "Expect userId (camelCase) matching JWT subject.");
        Assert.True(root.TryGetProperty("subscriptionId", out JsonElement n) && n.GetInt32() > 0, "Expect subscriptionId (camelCase).");
        Assert.False(root.TryGetProperty("UserId", out JsonElement _), "Pascal-case keys break Web defaults.");
        Assert.False(root.TryGetProperty("SubscriptionId", out JsonElement _), "Pascal-case keys break Web defaults.");
    }

    /// <summary>
    /// Tests the full CRUD lifecycle of newsletter subscriptions: Create, List, Get, Update, and Delete.
    /// </summary>
    [Fact]
    public async Task Crud_happy_path_create_list_get_update_delete()
    {
        using HttpClient client = fixture.Factory.CreateClient();
        (int userId, string email) = await AuthIntegrationFlows.RegisterVerifiedUserAsync(client, fixture);
        string access = await AuthIntegrationFlows.LoginAndGetAccessAsync(client, email, AuthIntegrationFlows.DEFAULT_PASSWORD);

        using HttpRequestMessage createReq = Authorized(HttpMethod.Post, $"/api/v1/users/{userId}/newsletter-subscriptions", access);
        createReq.Content = JsonContent.Create(MinimalNewsCreatePayload(), options: _jsonWeb);
        using HttpResponseMessage create = await client.SendAsync(createReq);
        Assert.Equal(HttpStatusCode.Created, create.StatusCode);
        using JsonDocument createdJson = JsonDocument.Parse(await create.Content.ReadAsStringAsync());
        Assert.Equal(userId, createdJson.RootElement.GetProperty("userId").GetInt32());
        int newsId = createdJson.RootElement.GetProperty("subscriptionId").GetInt32();
        Assert.True(newsId > 0);

        using HttpResponseMessage listResp = await client.SendAsync(Authorized(HttpMethod.Get, $"/api/v1/users/{userId}/newsletter-subscriptions", access));
        listResp.EnsureSuccessStatusCode();
        using JsonDocument listDoc = JsonDocument.Parse(await listResp.Content.ReadAsStringAsync());
        JsonElement items = listDoc.RootElement.GetProperty("items");
        Assert.Equal(JsonValueKind.Array, items.ValueKind);
        bool found = false;
        foreach (JsonElement item in items.EnumerateArray())
        {
            if (item.GetProperty("id").GetInt32() == newsId)
            {
                found = true;
                break;
            }
        }

        Assert.True(found);

        using HttpResponseMessage getOne = await client.SendAsync(
            Authorized(HttpMethod.Get, $"/api/v1/users/{userId}/newsletter-subscriptions/{newsId}", access));
        getOne.EnsureSuccessStatusCode();
        using (JsonDocument oneDoc = JsonDocument.Parse(await getOne.Content.ReadAsStringAsync()))
        {
            Assert.True(
                oneDoc.RootElement.TryGetProperty("isEnabled", out JsonElement en) && en.GetBoolean(),
                "New row should default to isEnabled true.");
        }

        object updateBody = new
        {
            id = newsId,
            keywords = new[] { "updated-keyword" },
            category = new[] { (int)NewsCategory.Business },
            languages = new[] { (int)Language.German },
            countries = new[] { (int)Country.Austria },
            sendOnWeekdays = new[] { (int)Weekdays.Friday },
            sendAtTimes = new[] { "18:00:00" },
            isEnabled = false,
        };
        using HttpRequestMessage putReq = Authorized(HttpMethod.Put, $"/api/v1/users/{userId}/newsletter-subscriptions/{newsId}", access);
        putReq.Content = JsonContent.Create(updateBody, options: _jsonWeb);
        using HttpResponseMessage putResp = await client.SendAsync(putReq);
        Assert.Equal(HttpStatusCode.NoContent, putResp.StatusCode);

        using HttpResponseMessage getUpdated = await client.SendAsync(
            Authorized(HttpMethod.Get, $"/api/v1/users/{userId}/newsletter-subscriptions/{newsId}", access));
        getUpdated.EnsureSuccessStatusCode();
        using JsonDocument updatedDoc = JsonDocument.Parse(await getUpdated.Content.ReadAsStringAsync());
        Assert.Equal("updated-keyword", updatedDoc.RootElement.GetProperty("keywords")[0].GetString());
        Assert.True(
            updatedDoc.RootElement.TryGetProperty("isEnabled", out JsonElement off) && !off.GetBoolean(),
            "PUT should persist isEnabled false.");

        using HttpResponseMessage del = await client.SendAsync(
            Authorized(HttpMethod.Delete, $"/api/v1/users/{userId}/newsletter-subscriptions/{newsId}", access));
        Assert.Equal(HttpStatusCode.NoContent, del.StatusCode);

        using HttpResponseMessage getMissing = await client.SendAsync(
            Authorized(HttpMethod.Get, $"/api/v1/users/{userId}/newsletter-subscriptions/{newsId}", access));
        Assert.Equal(HttpStatusCode.NotFound, getMissing.StatusCode);
    }

    /// <summary>
    /// Tests that querying subscriptions without an authorization header returns HTTP 401 Unauthorized.
    /// </summary>
    [Fact]
    public async Task List_without_bearer_returns_Unauthorized()
    {
        using HttpClient client = fixture.Factory.CreateClient();
        (int userId, _) = await AuthIntegrationFlows.RegisterUserAsync(client);

        using HttpResponseMessage response = await client.GetAsync($"/api/v1/users/{userId}/newsletter-subscriptions");

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    /// <summary>
    /// Tests that querying subscriptions with a malformed JWT token returns HTTP 401 Unauthorized.
    /// </summary>
    [Fact]
    public async Task List_with_malformed_bearer_returns_Unauthorized()
    {
        using HttpClient client = fixture.Factory.CreateClient();
        (int userId, _) = await AuthIntegrationFlows.RegisterUserAsync(client);

        using HttpRequestMessage request = new(HttpMethod.Get, $"/api/v1/users/{userId}/newsletter-subscriptions");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", JwtIntegrationTestTokens.MALFORMED_JWT_MATERIAL);

        using HttpResponseMessage response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    /// <summary>
    /// Tests that attempting to list subscriptions belonging to another user returns HTTP 403 Forbidden.
    /// </summary>
    [Fact]
    public async Task List_for_foreign_user_returns_Forbidden()
    {
        using HttpClient client = fixture.Factory.CreateClient();
        (int victimId, _) = await AuthIntegrationFlows.RegisterUserAsync(client);
        (_, string attackerEmail) = await AuthIntegrationFlows.RegisterUserAsync(client);
        string access = await AuthIntegrationFlows.LoginAndGetAccessAsync(client, attackerEmail, AuthIntegrationFlows.DEFAULT_PASSWORD);

        using HttpResponseMessage response = await client.SendAsync(
            Authorized(HttpMethod.Get, $"/api/v1/users/{victimId}/newsletter-subscriptions", access));

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    /// <summary>
    /// Tests that attempting to get a specific subscription belonging to another user returns HTTP 403 Forbidden.
    /// </summary>
    [Fact]
    public async Task Get_foreign_news_by_id_returns_Forbidden()
    {
        using HttpClient client = fixture.Factory.CreateClient();
        (int victimId, string victimEmail) = await AuthIntegrationFlows.RegisterVerifiedUserAsync(client, fixture);
        string victimAccess = await AuthIntegrationFlows.LoginAndGetAccessAsync(client, victimEmail, AuthIntegrationFlows.DEFAULT_PASSWORD);

        using HttpRequestMessage victimCreate = Authorized(HttpMethod.Post, $"/api/v1/users/{victimId}/newsletter-subscriptions", victimAccess);
        victimCreate.Content = JsonContent.Create(MinimalNewsCreatePayload(), options: _jsonWeb);
        using HttpResponseMessage victimResp = await client.SendAsync(victimCreate);
        victimResp.EnsureSuccessStatusCode();
        using JsonDocument doc = JsonDocument.Parse(await victimResp.Content.ReadAsStringAsync());
        int newsId = doc.RootElement.GetProperty("subscriptionId").GetInt32();

        (_, string attackerEmail) = await AuthIntegrationFlows.RegisterUserAsync(client);
        string attackerAccess = await AuthIntegrationFlows.LoginAndGetAccessAsync(client, attackerEmail, AuthIntegrationFlows.DEFAULT_PASSWORD);

        using HttpResponseMessage response = await client.SendAsync(
            Authorized(HttpMethod.Get, $"/api/v1/users/{victimId}/newsletter-subscriptions/{newsId}", attackerAccess));

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    /// <summary>
    /// Tests that attempting to create a subscription for another user ID returns HTTP 403 Forbidden due to IDOR policy.
    /// </summary>
    [Fact]
    public async Task Post_foreign_user_returns_Forbidden()
    {
        using HttpClient client = fixture.Factory.CreateClient();
        (int otherId, _) = await AuthIntegrationFlows.RegisterUserAsync(client);
        (int selfId, string selfEmail) = await AuthIntegrationFlows.RegisterVerifiedUserAsync(client, fixture);
        string access = await AuthIntegrationFlows.LoginAndGetAccessAsync(client, selfEmail, AuthIntegrationFlows.DEFAULT_PASSWORD);

        object body = new
        {
            keywords = new[] { "integration-news" },
            category = new[] { (int)NewsCategory.Technology },
            languages = new[] { (int)Language.English },
            countries = new[] { (int)Country.Germany },
            sendOnWeekdays = new[] { (int)Weekdays.Monday },
            sendAtTimes = new[] { "09:00:00" },
        };
        using HttpRequestMessage req = Authorized(HttpMethod.Post, $"/api/v1/users/{otherId}/newsletter-subscriptions", access);
        req.Content = JsonContent.Create(body, options: _jsonWeb);

        using HttpResponseMessage response = await client.SendAsync(req);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    /// <summary>
    /// Tests that attempting to update a subscription belonging to another user returns HTTP 403 Forbidden.
    /// </summary>
    [Fact]
    public async Task Put_when_news_owned_by_another_user_returns_Forbidden()
    {
        using HttpClient client = fixture.Factory.CreateClient();
        (int victimId, string victimEmail) = await AuthIntegrationFlows.RegisterVerifiedUserAsync(client, fixture);
        string victimAccess = await AuthIntegrationFlows.LoginAndGetAccessAsync(client, victimEmail, AuthIntegrationFlows.DEFAULT_PASSWORD);

        using HttpRequestMessage victimCreate = Authorized(HttpMethod.Post, $"/api/v1/users/{victimId}/newsletter-subscriptions", victimAccess);
        victimCreate.Content = JsonContent.Create(MinimalNewsCreatePayload(), options: _jsonWeb);
        using HttpResponseMessage victimNewsResp = await client.SendAsync(victimCreate);
        victimNewsResp.EnsureSuccessStatusCode();
        using JsonDocument victimJson = JsonDocument.Parse(await victimNewsResp.Content.ReadAsStringAsync());
        int victimNewsId = victimJson.RootElement.GetProperty("subscriptionId").GetInt32();

        (_, string attackerEmail) = await AuthIntegrationFlows.RegisterUserAsync(client);
        string attackerAccess = await AuthIntegrationFlows.LoginAndGetAccessAsync(client, attackerEmail, AuthIntegrationFlows.DEFAULT_PASSWORD);

        object attackerUpdate = new
        {
            id = victimNewsId,
            keywords = new[] { "stolen-update" },
            category = new[] { (int)NewsCategory.Business },
            languages = new[] { (int)Language.English },
            countries = new[] { (int)Country.Germany },
            sendOnWeekdays = new[] { (int)Weekdays.Tuesday },
            sendAtTimes = new[] { "10:00:00" },
        };
        using HttpRequestMessage putReq = Authorized(HttpMethod.Put, $"/api/v1/users/{victimId}/newsletter-subscriptions/{victimNewsId}", attackerAccess);
        putReq.Content = JsonContent.Create(attackerUpdate, options: _jsonWeb);

        using HttpResponseMessage response = await client.SendAsync(putReq);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    /// <summary>
    /// Tests that deleting all subscriptions returns their number and keeps the subscriptions of other users.
    /// </summary>
    [Fact]
    public async Task Delete_all_only_deletes_own_subscriptions()
    {
        // Arrange
        using HttpClient client = fixture.Factory.CreateClient();
        (int userId, string token) = await CreateUserWithSubscriptionsAsync(2);
        (int otherId, string otherToken) = await CreateUserWithSubscriptionsAsync(1);

        // Act
        using HttpRequestMessage delete = Authorized(HttpMethod.Delete, $"/api/v1/users/{userId}/newsletter-subscriptions", token);
        using HttpResponseMessage response = await client.SendAsync(delete);

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(2, (await response.Content.ReadFromJsonAsync<JsonElement>()).EnumerateObject().Single().Value.GetInt32());
        Assert.Equal((0, 1), (await CountAsync(userId, token), await CountAsync(otherId, otherToken)));

        async Task<(int UserId, string Token)> CreateUserWithSubscriptionsAsync(int count)
        {
            (int id, string email) = await AuthIntegrationFlows.RegisterVerifiedUserAsync(client, fixture);
            string access = await AuthIntegrationFlows.LoginAndGetAccessAsync(client, email, AuthIntegrationFlows.DEFAULT_PASSWORD);
            for (int i = 0; i < count; i++)
            {
                using HttpRequestMessage create = Authorized(HttpMethod.Post, $"/api/v1/users/{id}/newsletter-subscriptions", access);
                create.Content = JsonContent.Create(MinimalNewsCreatePayload(), options: _jsonWeb);
                using HttpResponseMessage created = await client.SendAsync(create);
                Assert.Equal(HttpStatusCode.Created, created.StatusCode);
            }

            return (id, access);
        }

        async Task<int> CountAsync(int id, string access)
        {
            using HttpRequestMessage list = Authorized(HttpMethod.Get, $"/api/v1/users/{id}/newsletter-subscriptions", access);
            using HttpResponseMessage listed = await client.SendAsync(list);
            return (await listed.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("items").GetArrayLength();
        }
    }

    /// <summary>
    /// Tests that users cannot read, change, or delete another user's subscription through their own route. They get the
    /// same response as for one that does not exist, so they cannot find out which ones exist (L3).
    /// </summary>
    [Fact]
    public async Task Foreign_news_on_own_route_looks_like_missing_news()
    {
        // Arrange
        using HttpClient client = fixture.Factory.CreateClient();
        (int ownerId, string ownerEmail) = await AuthIntegrationFlows.RegisterVerifiedUserAsync(client, fixture);
        string ownerToken = await AuthIntegrationFlows.LoginAndGetAccessAsync(client, ownerEmail, AuthIntegrationFlows.DEFAULT_PASSWORD);
        using HttpRequestMessage create = Authorized(HttpMethod.Post, $"/api/v1/users/{ownerId}/newsletter-subscriptions", ownerToken);
        create.Content = JsonContent.Create(MinimalNewsCreatePayload(), options: _jsonWeb);
        using HttpResponseMessage created = await client.SendAsync(create);
        int newsId = (await created.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("subscriptionId").GetInt32();
        string before = await ReadAsync(ownerId, ownerToken);

        (int otherId, string otherEmail) = await AuthIntegrationFlows.RegisterVerifiedUserAsync(client, fixture);
        string otherToken = await AuthIntegrationFlows.LoginAndGetAccessAsync(client, otherEmail, AuthIntegrationFlows.DEFAULT_PASSWORD);

        // Act & Assert 1: same response for a foreign and a missing subscription
        foreach (HttpMethod method in new[] { HttpMethod.Get, HttpMethod.Put, HttpMethod.Patch, HttpMethod.Delete })
            Assert.Equal(await SendAsync(method, int.MaxValue), await SendAsync(method, newsId));

        // Assert 2: nothing has changed
        Assert.Equal(before, await ReadAsync(ownerId, ownerToken));

        async Task<(HttpStatusCode, string)> SendAsync(HttpMethod method, int id)
        {
            using HttpRequestMessage request = Authorized(method, $"/api/v1/users/{otherId}/newsletter-subscriptions/{id}", otherToken);
            if (method == HttpMethod.Put)
                request.Content = JsonContent.Create(new { id, sendOnWeekdays = new[] { "Tuesday" }, sendAtTimes = new[] { "10:00:00" }, keywords = new[] { "x" } });
            else if (method == HttpMethod.Patch)
                request.Content = JsonContent.Create(new { isEnabled = false });
            using HttpResponseMessage response = await client.SendAsync(request);
            Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
            JsonElement problem = await response.Content.ReadFromJsonAsync<JsonElement>();
            return (response.StatusCode, problem.GetProperty("title").GetString() + problem.TryGetProperty("detail", out JsonElement detail) + detail);
        }

        async Task<string> ReadAsync(int userId, string token)
        {
            using HttpRequestMessage request = Authorized(HttpMethod.Get, $"/api/v1/users/{userId}/newsletter-subscriptions/{newsId}", token);
            using HttpResponseMessage response = await client.SendAsync(request);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            return await response.Content.ReadAsStringAsync();
        }
    }

    /// <summary>
    /// Tests that requesting a non-existent subscription ID returns HTTP 404 NotFound.
    /// </summary>
    [Fact]
    public async Task Get_by_id_unknown_news_returns_NotFound()
    {
        using HttpClient client = fixture.Factory.CreateClient();
        (int userId, string email) = await AuthIntegrationFlows.RegisterUserAsync(client);
        string access = await AuthIntegrationFlows.LoginAndGetAccessAsync(client, email, AuthIntegrationFlows.DEFAULT_PASSWORD);

        using HttpResponseMessage response = await client.SendAsync(
            Authorized(HttpMethod.Get, $"/api/v1/users/{userId}/newsletter-subscriptions/{int.MaxValue}", access));

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    /// <summary>
    /// Tests that deleting a non-existent subscription ID returns HTTP 404 NotFound.
    /// </summary>
    [Fact]
    public async Task Delete_unknown_news_returns_NotFound()
    {
        using HttpClient client = fixture.Factory.CreateClient();
        (int userId, string email) = await AuthIntegrationFlows.RegisterUserAsync(client);
        string access = await AuthIntegrationFlows.LoginAndGetAccessAsync(client, email, AuthIntegrationFlows.DEFAULT_PASSWORD);

        using HttpResponseMessage response = await client.SendAsync(
            Authorized(HttpMethod.Delete, $"/api/v1/users/{userId}/newsletter-subscriptions/{int.MaxValue}", access));

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    /// <summary>
    /// Tests that attempting to delete all subscriptions belonging to another user returns HTTP 403 Forbidden.
    /// </summary>
    [Fact]
    public async Task Delete_all_for_foreign_user_returns_Forbidden()
    {
        using HttpClient client = fixture.Factory.CreateClient();
        (int victimId, _) = await AuthIntegrationFlows.RegisterUserAsync(client);
        (_, string attackerEmail) = await AuthIntegrationFlows.RegisterUserAsync(client);
        string access = await AuthIntegrationFlows.LoginAndGetAccessAsync(client, attackerEmail, AuthIntegrationFlows.DEFAULT_PASSWORD);

        using HttpResponseMessage response = await client.SendAsync(
            Authorized(HttpMethod.Delete, $"/api/v1/users/{victimId}/newsletter-subscriptions", access));

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    /// <summary>
    /// Tests that a schedule with a send time inside the DST spring-forward gap (Sunday 02:30, Europe/Berlin) is accepted.
    /// Previously the next-slot calculation threw, the API returned 500 although the row was already stored,
    /// and a client retry created a duplicate subscription.
    /// </summary>
    [Fact]
    public async Task Post_news_with_send_time_in_dst_gap_returns_Created()
    {
        using HttpClient client = fixture.Factory.CreateClient();
        (int userId, string email) = await AuthIntegrationFlows.RegisterVerifiedUserAsync(client, fixture);
        string access = await AuthIntegrationFlows.LoginAndGetAccessAsync(client, email, AuthIntegrationFlows.DEFAULT_PASSWORD);

        using HttpRequestMessage createReq = Authorized(HttpMethod.Post, $"/api/v1/users/{userId}/newsletter-subscriptions", access);
        createReq.Content = JsonContent.Create(
            new
            {
                keywords = new[] { "dst-gap" },
                category = new[] { (int)NewsCategory.Technology },
                languages = new[] { (int)Language.English },
                countries = new[] { (int)Country.Germany },
                sendOnWeekdays = new[] { (int)Weekdays.Sunday },
                sendAtTimes = new[] { "02:30:00" },
            },
            options: _jsonWeb);

        using HttpResponseMessage create = await client.SendAsync(createReq);
        Assert.Equal(HttpStatusCode.Created, create.StatusCode);

        using HttpResponseMessage list = await client.SendAsync(Authorized(HttpMethod.Get, $"/api/v1/users/{userId}/newsletter-subscriptions", access));
        list.EnsureSuccessStatusCode();
        using JsonDocument listJson = JsonDocument.Parse(await list.Content.ReadAsStringAsync());
        Assert.Equal(1, listJson.RootElement.GetProperty("totalCount").GetInt32());
    }

    /// <summary>
    /// Tests that changing the schedule recomputes the stored next slot from the new schedule (H2).
    /// Previously the slot of the old schedule was kept, so the next mail still went out at the old time.
    /// </summary>
    [Fact]
    public async Task Put_news_with_changed_schedule_recomputes_next_digest_slot()
    {
        using HttpClient client = fixture.Factory.CreateClient();
        (int userId, string email) = await AuthIntegrationFlows.RegisterVerifiedUserAsync(client, fixture);
        string access = await AuthIntegrationFlows.LoginAndGetAccessAsync(client, email, AuthIntegrationFlows.DEFAULT_PASSWORD);

        using HttpRequestMessage createReq = Authorized(HttpMethod.Post, $"/api/v1/users/{userId}/newsletter-subscriptions", access);
        createReq.Content = JsonContent.Create(MinimalNewsCreatePayload(), options: _jsonWeb); // Monday 09:00
        using HttpResponseMessage create = await client.SendAsync(createReq);
        create.EnsureSuccessStatusCode();
        using JsonDocument created = JsonDocument.Parse(await create.Content.ReadAsStringAsync());
        int newsId = created.RootElement.GetProperty("subscriptionId").GetInt32();
        DateTime? slotBefore = await ReadNextDigestSlotUtcAsync(newsId);

        Weekdays[] everyDay = [Weekdays.Monday, Weekdays.Tuesday, Weekdays.Wednesday, Weekdays.Thursday, Weekdays.Friday, Weekdays.Saturday, Weekdays.Sunday];
        TimeOnly newTime = new(5, 17);
        using HttpRequestMessage putReq = Authorized(HttpMethod.Put, $"/api/v1/users/{userId}/newsletter-subscriptions/{newsId}", access);
        putReq.Content = JsonContent.Create(
            new
            {
                id = newsId,
                keywords = new[] { "integration-news" },
                category = new[] { (int)NewsCategory.Technology },
                languages = new[] { (int)Language.English },
                countries = new[] { (int)Country.Germany },
                sendOnWeekdays = everyDay.Select(d => (int)d).ToArray(),
                sendAtTimes = new[] { "05:17:00" },
            },
            options: _jsonWeb);
        using HttpResponseMessage put = await client.SendAsync(putReq);
        Assert.Equal(HttpStatusCode.NoContent, put.StatusCode);

        DateTime? slotAfter = await ReadNextDigestSlotUtcAsync(newsId);
        DateTime? expected = NewsletterNextRunCalculator.ComputeNextOccurrenceUtcAfter(
            everyDay, [newTime], TimeZoneInfo.FindSystemTimeZoneById("Europe/Berlin"), DateTime.UtcNow);

        Assert.NotNull(slotBefore);
        Assert.Equal(expected, slotAfter);
        Assert.NotEqual(slotBefore, slotAfter);
    }

    /// <summary>
    /// The website shows when the next newsletter comes. It is in UTC and follows the send times in Berlin. Paused newsletters
    /// have none.
    /// </summary>
    [Fact]
    public async Task Get_news_returns_next_delivery_only_while_enabled()
    {
        using HttpClient client = fixture.Factory.CreateClient();
        (int userId, string email) = await AuthIntegrationFlows.RegisterVerifiedUserAsync(client, fixture);
        string access = await AuthIntegrationFlows.LoginAndGetAccessAsync(client, email, AuthIntegrationFlows.DEFAULT_PASSWORD);
        using HttpRequestMessage createReq = Authorized(HttpMethod.Post, $"/api/v1/users/{userId}/newsletter-subscriptions", access);
        createReq.Content = JsonContent.Create(MinimalNewsCreatePayload(), options: _jsonWeb); // Monday 09:00
        using HttpResponseMessage create = await client.SendAsync(createReq);
        int newsId = (await create.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("subscriptionId").GetInt32();
        DateTime? expected = NewsletterNextRunCalculator.ComputeNextOccurrenceUtcAfter(
            [Weekdays.Monday], [new TimeOnly(9, 0)], TimeZoneInfo.FindSystemTimeZoneById("Europe/Berlin"), DateTime.UtcNow);

        JsonElement enabled = await GetNewsAsync();
        using HttpRequestMessage pause = Authorized(HttpMethod.Patch, $"/api/v1/users/{userId}/newsletter-subscriptions/{newsId}", access);
        pause.Content = JsonContent.Create(new { isEnabled = false }, options: _jsonWeb);
        Assert.Equal(HttpStatusCode.NoContent, (await client.SendAsync(pause)).StatusCode);
        JsonElement paused = await GetNewsAsync();

        string nextDelivery = enabled.GetProperty("nextDeliveryUtc").GetString()!;
        Assert.EndsWith("Z", nextDelivery, StringComparison.Ordinal);
        Assert.Equal(expected, DateTime.Parse(nextDelivery, System.Globalization.CultureInfo.InvariantCulture,
            System.Globalization.DateTimeStyles.AdjustToUniversal | System.Globalization.DateTimeStyles.AssumeUniversal));
        Assert.Equal(JsonValueKind.Null, paused.GetProperty("nextDeliveryUtc").ValueKind);

        async Task<JsonElement> GetNewsAsync()
        {
            using HttpResponseMessage response = await client.SendAsync(
                Authorized(HttpMethod.Get, $"/api/v1/users/{userId}/newsletter-subscriptions/{newsId}", access));
            response.EnsureSuccessStatusCode();
            return await response.Content.ReadFromJsonAsync<JsonElement>();
        }
    }

    private async Task<DateTime?> ReadNextDigestSlotUtcAsync(int newsId)
    {
        await using MySqlConnection connection = new(fixture.ConnectionString);
        await connection.OpenAsync();
        await using MySqlCommand command = connection.CreateCommand();
        command.CommandText = "SELECT NextDigestSlotUtc FROM news WHERE Id = @id";
        command.Parameters.AddWithValue("@id", newsId);
        object? value = await command.ExecuteScalarAsync();
        return value is DateTime slot ? DateTime.SpecifyKind(slot, DateTimeKind.Utc) : null;
    }

    private static HttpRequestMessage Authorized(HttpMethod method, string relativeUri, string accessToken)
    {
        HttpRequestMessage request = new(method, relativeUri);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
        return request;
    }
}

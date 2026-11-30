using System.Net;
using System.Text.RegularExpressions;
using Hermes.Application.Constants;
using Hermes.Application.Ports.Outbound.Persistence;
using Hermes.Application.Ports.Outbound.Security;
using Hermes.Domain.Entities;
using Hermes.Domain.Enums;
using Hermes.Domain.ValueObjects;
using Hermes.Infrastructure.Adapters.Outbound.Persistence.Data;
using Hermes.IntegrationTests.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Hermes.IntegrationTests.News;

/// <summary>
/// Verifies the endpoint behind the unsubscribe link (M15). All requests are sent without login.
/// </summary>
[Trait("Integration", "Docker")]
[Collection(nameof(HermesIntegrationCollection))]
public sealed class NewsletterUnsubscribeIntegrationTests(MySqlApiFixture fixture)
{
    private static readonly DateTime _storedSlotUtc = new(2030, 1, 7, 8, 0, 0, DateTimeKind.Utc);

    /// <summary>
    /// Tests that opening the link only shows a confirmation page. Mail scanners open links automatically and must not
    /// unsubscribe anyone. The page must be able to use its own styles, but must not be cached or leak the token.
    /// </summary>
    [Fact]
    public async Task Get_shows_confirmation_page_without_unsubscribing()
    {
        // Arrange
        using HttpClient client = fixture.Factory.CreateClient();
        NewsletterSubscription news = await CreateSubscriptionAsync();

        // Act
        using HttpResponseMessage response = await client.GetAsync(UnsubscribeUrl(news.UserId, news.Id));
        string html = await response.Content.ReadAsStringAsync();

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("text/html", response.Content.Headers.ContentType?.MediaType);
        Assert.Contains($"Newsletter #{news.Id.Value} abbestellen?", html);
        Assert.Contains("<form method=\"post\">", html);
        Assert.True((await LoadAsync(news.Id))!.IsEnabled);

        string contentSecurityPolicy = Assert.Single(response.Headers.GetValues("Content-Security-Policy"));
        string nonce = WebUtility.HtmlDecode(Regex.Match(html, "<style nonce=\"([^\"]+)\">").Groups[1].Value);
        Assert.NotEmpty(nonce);
        Assert.Contains($"style-src 'nonce-{nonce}'", contentSecurityPolicy);
        Assert.Contains("form-action 'self'", contentSecurityPolicy);
        Assert.DoesNotContain("unsafe-inline", contentSecurityPolicy);
        Assert.Equal("no-referrer", Assert.Single(response.Headers.GetValues("Referrer-Policy")));
        Assert.True(response.Headers.CacheControl?.NoStore);
    }

    /// <summary>
    /// Tests that a POST request pauses exactly the newsletter from the link, for every body format that mail clients
    /// may send (RFC 8058) and for the button on the confirmation page (empty form). Repeating it also succeeds.
    /// </summary>
    [Theory]
    [InlineData("one-click-urlencoded")]
    [InlineData("one-click-multipart")]
    [InlineData("confirmation-page")]
    [InlineData("no-body")]
    public async Task Post_pauses_only_the_linked_newsletter(string requestKind)
    {
        // Arrange
        using HttpClient client = fixture.Factory.CreateClient();
        NewsletterSubscription news = await CreateSubscriptionAsync();
        NewsletterSubscription otherNewsOfSameUser = await CreateSubscriptionAsync(news.UserId);
        NewsletterSubscription newsOfOtherUser = await CreateSubscriptionAsync();
        string url = UnsubscribeUrl(news.UserId, news.Id);

        // Act
        using HttpContent? firstBody = CreateBody(requestKind);
        using HttpResponseMessage first = await client.PostAsync(url, firstBody);
        using HttpContent? secondBody = CreateBody(requestKind);
        using HttpResponseMessage second = await client.PostAsync(url, secondBody);

        // Assert
        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        Assert.Contains($"Newsletter #{news.Id.Value} ist abbestellt", await first.Content.ReadAsStringAsync());
        Assert.Equal(HttpStatusCode.OK, second.StatusCode);

        NewsletterSubscription stored = (await LoadAsync(news.Id))!;
        Assert.False(stored.IsEnabled);
        Assert.Equal(["unsubscribe-test"], stored.Keywords); // the configuration is kept
        Assert.Equal(_storedSlotUtc, stored.NextDigestSlotUtc);
        Assert.True((await LoadAsync(otherNewsOfSameUser.Id))!.IsEnabled);
        Assert.True((await LoadAsync(newsOfOtherUser.Id))!.IsEnabled);
    }

    /// <summary>
    /// Tests that invalid links show an error page with other ways to unsubscribe, for both methods.
    /// </summary>
    [Theory]
    [InlineData("")]
    [InlineData("?token=")]
    [InlineData("?token=forged")]
    [InlineData("?token=AQAAAAEAAAABAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA")]
    [InlineData("?token=%3Cscript%3Ealert(1)%3C/script%3E")]
    public async Task Invalid_link_returns_BadRequest_page(string query)
    {
        // Arrange
        using HttpClient client = fixture.Factory.CreateClient();
        string url = $"/{NewsletterLinkConstants.UNSUBSCRIBE_PATH}{query}";

        // Act
        using HttpResponseMessage opened = await client.GetAsync(url);
        using HttpResponseMessage posted = await client.PostAsync(url, null);

        // Assert
        foreach (HttpResponseMessage response in new[] { opened, posted })
        {
            string html = await response.Content.ReadAsStringAsync();
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
            Assert.Equal("text/html", response.Content.Headers.ContentType?.MediaType);
            Assert.Contains("Dieser Abmelde-Link ist ungültig", WebUtility.HtmlDecode(html));
            Assert.Contains("mailto:support@example.com", html);
            Assert.DoesNotContain("<script", html);
        }
    }

    /// <summary>
    /// Tests that unsubscribing from a deleted newsletter succeeds, because no further mails are sent in this case either.
    /// </summary>
    [Fact]
    public async Task Post_for_deleted_newsletter_returns_OK()
    {
        // Arrange
        using HttpClient client = fixture.Factory.CreateClient();
        NewsletterSubscription news = await CreateSubscriptionAsync();
        using (IServiceScope scope = fixture.Factory.Services.CreateScope())
            await scope.ServiceProvider.GetRequiredService<INewsletterSubscriptionRepository>().DeleteAllNewsByUserAsync(news.UserId);

        // Act
        using HttpResponseMessage response = await client.PostAsync(UnsubscribeUrl(news.UserId, news.Id), null);

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Null(await LoadAsync(news.Id));
    }

    /// <summary>
    /// Tests that a token only affects newsletters of its own user, even if it is signed correctly.
    /// </summary>
    [Fact]
    public async Task Post_with_token_of_another_user_changes_nothing()
    {
        // Arrange
        using HttpClient client = fixture.Factory.CreateClient();
        NewsletterSubscription news = await CreateSubscriptionAsync();
        NewsletterSubscription newsOfOtherUser = await CreateSubscriptionAsync();

        // Act
        using HttpResponseMessage response = await client.PostAsync(UnsubscribeUrl(news.UserId, newsOfOtherUser.Id), null);

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.True((await LoadAsync(newsOfOtherUser.Id))!.IsEnabled);
    }

    private static HttpContent? CreateBody(string requestKind) => requestKind switch
    {
        "one-click-urlencoded" => new FormUrlEncodedContent([new("List-Unsubscribe", "One-Click")]),
        "one-click-multipart" => new MultipartFormDataContent { { new StringContent("One-Click"), "List-Unsubscribe" } },
        "confirmation-page" => new FormUrlEncodedContent([]),
        "no-body" => null,
        _ => throw new ArgumentOutOfRangeException(nameof(requestKind), requestKind, "Unknown request kind."),
    };

    private string UnsubscribeUrl(UserId userId, NewsletterId newsId)
    {
        string token = fixture.Factory.Services.GetRequiredService<IUnsubscribeTokenProvider>().CreateToken(userId, newsId);
        return $"/{NewsletterLinkConstants.UNSUBSCRIBE_PATH}?{NewsletterLinkConstants.UNSUBSCRIBE_TOKEN_PARAMETER}={token}";
    }

    private async Task<NewsletterSubscription> CreateSubscriptionAsync(UserId? owner = null)
    {
        if (owner is null)
        {
            using HttpClient client = fixture.Factory.CreateClient();
            (int userId, _) = await AuthIntegrationFlows.RegisterVerifiedUserAsync(client, fixture);
            owner = new UserId(userId);
        }

        NewsletterSubscription news = NewsletterSubscription.CreateForUser(owner.Value);
        news.UpdateFilters(["unsubscribe-test"], null, null, null);
        news.AssignDigestSchedule(ScheduleWindow.EnsureForDigestScheduling([Weekdays.Monday], [new TimeOnly(9, 0)]));
        news.SetNextDigestSlot(_storedSlotUtc);

        using IServiceScope scope = fixture.Factory.Services.CreateScope();
        INewsletterSubscriptionRepository repository = scope.ServiceProvider.GetRequiredService<INewsletterSubscriptionRepository>();
        Assert.True(await repository.TrySetNewsAsync(news, NewsletterSubscription.MAX_SUBSCRIPTIONS_PER_USER));
        return news;
    }

    private async Task<NewsletterSubscription?> LoadAsync(NewsletterId newsId)
    {
        using IServiceScope scope = fixture.Factory.Services.CreateScope();
        HermesDbContext db = scope.ServiceProvider.GetRequiredService<HermesDbContext>();
        return await db.NewsletterSubscriptions.AsNoTracking().FirstOrDefaultAsync(n => n.Id == newsId);
    }
}

using System.Net;
using System.Text.RegularExpressions;
using FluentResults;
using Hermes.Application.DTOs.NewsArticle;
using Hermes.Application.Options.External;
using Hermes.Application.Options.Newsletter;
using Hermes.Application.Ports.Inbound;
using Hermes.Application.Ports.Outbound.Persistence;
using Hermes.Application.Services.Newsletter;
using Hermes.Domain.Entities;
using Hermes.Domain.Enums;
using Hermes.Domain.ValueObjects;
using Hermes.Infrastructure.Adapters.Outbound.Security;
using Hermes.IntegrationTests.Infrastructure;
using Hermes.Notifications.Adapters.Outbound.Rendering.Services;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using MimeKit;
using Moq;

namespace Hermes.IntegrationTests.News;

/// <summary>
/// Delivers real newsletter mails over SMTP to a MailHog container and uses the unsubscribe link from the delivered mail.
/// Only the news API is replaced; database, rendering, SMTP, link signing, and the API endpoint are real.
/// </summary>
[Trait("Integration", "Docker")]
[Collection(nameof(HermesIntegrationCollection))]
public sealed class NewsletterMailDeliveryIntegrationTests(MySqlApiFixture fixture) : IAsyncLifetime
{
    private readonly MailHogServer _mailHog = new();

    public Task InitializeAsync() => _mailHog.StartAsync();

    public Task DisposeAsync() => _mailHog.DisposeAsync().AsTask();

    /// <summary>
    /// Tests the complete path (M15): the delivered mail contains the same link in its header, HTML, and plain text. Opening
    /// it changes nothing, a one-click request unsubscribes, and after that no further mail is delivered.
    /// </summary>
    [Fact]
    public async Task Link_from_delivered_newsletter_unsubscribes_and_stops_further_mails()
    {
        // Arrange
        using HttpClient client = fixture.Factory.CreateClient();
        (int id, string email) = await AuthIntegrationFlows.RegisterVerifiedUserAsync(client, fixture);
        UserId userId = new(id);
        NewsletterId newsId = await CreateSubscriptionAsync(userId);

        // Act 1: deliver
        Assert.True((await SendDigestAsync(userId, newsId)).Value);
        using MimeMessage mail = Assert.Single(await _mailHog.GetMailsAsync(email));

        // Assert 1: one-click headers (RFC 8058), and both links work
        string unsubscribeUrl = Regex.Match(mail.Headers[HeaderId.ListUnsubscribe] ?? string.Empty, "^<(https?://[^>]+)>$").Groups[1].Value;
        Assert.StartsWith("http://localhost:5165/api/v1/newsletter-subscriptions/unsubscribe?token=", unsubscribeUrl);
        Assert.Equal("List-Unsubscribe=One-Click", mail.Headers[HeaderId.ListUnsubscribePost]);
        Assert.Equal(unsubscribeUrl, ReadFooterLink(mail, "Abmelden"));
        Assert.Equal("https://localhost:7016/news-settings", ReadFooterLink(mail, "Einstellungen ändern"));
        Assert.Equal(
            ["text/plain", "text/html"],
            Assert.IsType<MultipartAlternative>(mail.Body).Select(format => format.ContentType.MimeType));
        Assert.Contains($"Abmelden: {unsubscribeUrl}", mail.TextBody?.ReplaceLineEndings("\n").Split('\n') ?? []);

        // Act 2: open the link (like a mail scanner); the newsletter is still delivered
        string pathAndQuery = new Uri(unsubscribeUrl).PathAndQuery;
        using HttpResponseMessage opened = await client.GetAsync(pathAndQuery);
        Assert.Equal(HttpStatusCode.OK, opened.StatusCode);
        Assert.True((await SendDigestAsync(userId, newsId)).Value);

        // Act 3: one-click request (like Gmail); nothing is delivered any more
        using FormUrlEncodedContent oneClickBody = new([new("List-Unsubscribe", "One-Click")]);
        using HttpResponseMessage unsubscribed = await client.PostAsync(pathAndQuery, oneClickBody);
        Assert.Equal(HttpStatusCode.OK, unsubscribed.StatusCode);
        Assert.False((await SendDigestAsync(userId, newsId)).Value);
        Assert.Equal(2, (await _mailHog.GetMailsAsync(email)).Count);
    }

    /// <summary>
    /// Tests that no newsletter is delivered to an unverified address (H5), even if an active subscription exists,
    /// e.g. because the address changed later.
    /// </summary>
    [Fact]
    public async Task Newsletter_is_not_delivered_to_unverified_address()
    {
        // Arrange
        using HttpClient client = fixture.Factory.CreateClient();
        (int id, string email) = await AuthIntegrationFlows.RegisterUserAsync(client);
        UserId userId = new(id);
        NewsletterId newsId = await CreateSubscriptionAsync(userId);

        // Act & Assert
        Assert.False((await SendDigestAsync(userId, newsId)).Value);
        Assert.Empty(await _mailHog.GetMailsAsync(email));

        await fixture.MarkEmailVerifiedAsync(id);
        Assert.True((await SendDigestAsync(userId, newsId)).Value);
        using MimeMessage mail = Assert.Single(await _mailHog.GetMailsAsync(email));
    }

    private async Task<NewsletterId> CreateSubscriptionAsync(UserId userId)
    {
        NewsletterSubscription news = NewsletterSubscription.CreateForUser(userId);
        news.UpdateFilters(["mail-delivery"], null, null, null);
        news.AssignDigestSchedule(ScheduleWindow.EnsureForDigestScheduling([Weekdays.Monday], [new TimeOnly(9, 0)]));

        using IServiceScope scope = fixture.Factory.Services.CreateScope();
        INewsletterSubscriptionRepository repository = scope.ServiceProvider.GetRequiredService<INewsletterSubscriptionRepository>();
        Assert.True(await repository.TrySetNewsAsync(news, NewsletterSubscription.MAX_SUBSCRIPTIONS_PER_USER));
        return news.Id;
    }

    /// <summary>
    /// Sends a digest like the worker does. The link is signed by a separate instance that only shares the configured key with the API.
    /// </summary>
    private async Task<Result<bool>> SendDigestAsync(UserId userId, NewsletterId newsId)
    {
        using IServiceScope scope = fixture.Factory.Services.CreateScope();

        Mock<IArticleFetchingService> articles = new();
        articles.Setup(service => service.FetchArticlesForSubscriptionAsync(It.IsAny<NewsletterSubscription>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync([new NewsArticle("1", "https://news.example.com/1", "Überschrift", "Beschreibung", ["Technology"], null)]);

        NewsletterDigestService digestService = new(
            scope.ServiceProvider.GetRequiredService<IUserStore>(),
            scope.ServiceProvider.GetRequiredService<INewsletterSubscriptionStore>(),
            articles.Object,
            _mailHog.CreateSmtpClient(),
            new NewsletterRenderer(),
            new HmacUnsubscribeTokenProvider(Options.Create(new UnsubscribeOptions { SigningKey = IntegrationTestAuthOptions.UNSUBSCRIBE_SIGNING_KEY })),
            scope.ServiceProvider.GetRequiredService<IOptions<HermesSiteUrlsOptions>>(),
            scope.ServiceProvider.GetRequiredService<IOptions<NewsletterOptions>>(),
            TimeProvider.System);

        return await digestService.SendAsync(userId, newsId, DateTime.UtcNow);
    }

    private static string ReadFooterLink(MimeMessage mail, string linkText) =>
        WebUtility.HtmlDecode(Regex.Match(mail.HtmlBody ?? string.Empty, $"<a href=\"([^\"]+)\"[^>]*>{linkText}</a>").Groups[1].Value);
}

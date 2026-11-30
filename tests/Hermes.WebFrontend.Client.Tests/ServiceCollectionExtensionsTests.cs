using System.Net;
using Hermes.WebFrontend.Client.Services.Api;
using Hermes.WebFrontend.Client.Services.Auth;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Hermes.WebFrontend.Client.Tests;

/// <summary>
/// Tests that the services of the app are configured correctly.
/// </summary>
public sealed class ServiceCollectionExtensionsTests
{
    /// <summary>Rejects all API requests, because nobody is signed in.</summary>
    private sealed class FakeWebsite : HttpMessageHandler
    {
        public List<HttpRequestMessage> Requests { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Requests.Add(request);
            bool isForApi = request.RequestUri!.AbsolutePath.StartsWith("/api/", StringComparison.Ordinal);
            return Task.FromResult(new HttpResponseMessage(isForApi ? HttpStatusCode.Unauthorized : HttpStatusCode.NoContent));
        }
    }

    /// <summary>
    /// Tests that the app sends all requests to the website, so it does not need to know where the API is (F6). The website
    /// only uses the session with the header of the app. If a request is rejected, the app must renew the session (F7), and
    /// everything else in the app must notice if it has ended.
    /// </summary>
    [Fact]
    public async Task App_Should_SendAllRequestsToWebsite_AndNoticeEndOfSession()
    {
        // Arrange
        FakeWebsite website = new();
        ServiceCollection services = new();
        services.AddLogging();
        services.AddHermesClientServices(new Uri("https://hermes.example/"));
        services.ConfigureHttpClientDefaults(client => client.ConfigurePrimaryHttpMessageHandler(() => website));
        await using ServiceProvider provider = services.BuildServiceProvider();
        await using AsyncServiceScope app = provider.CreateAsyncScope();

        // Act
        await app.ServiceProvider.GetRequiredService<IUserApiClient>().GetUserProfileAsync(42);
        bool isSignedIn = await app.ServiceProvider.GetRequiredService<UserSession>().GetUserAsync() is not null;

        // Assert: the session already knows that nobody is signed in, so it does not ask again
        Assert.False(isSignedIn);
        Assert.Equal(
            ["GET https://hermes.example/api/v1/users/42", "POST https://hermes.example/session/renew"],
            website.Requests.Select(request => $"{request.Method} {request.RequestUri}"));
        Assert.All(website.Requests, request => Assert.Equal([AppHeader.VALUE], request.Headers.GetValues(AppHeader.NAME)));
    }
}

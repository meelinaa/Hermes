using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Hermes.Application.Services.Security;
using Hermes.Domain.Entities;
using Hermes.Domain.ValueObjects;
using Hermes.Infrastructure.Adapters.Outbound.Persistence.Data;
using Hermes.IntegrationTests.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Hermes.IntegrationTests.Auth;

/// <summary>
/// Tests what happens when the same refresh token is used several times. Shortly after it has been replaced, this is
/// normal, e.g. with several tabs. Later, it means that somebody may have stolen the token.
/// </summary>
[Trait("Integration", "Docker")]
[Collection(nameof(HermesIntegrationCollection))]
public sealed class AuthRefreshConcurrencyIntegrationTests(MySqlApiFixture fixture)
{
    /// <summary>
    /// Tests that several tabs can renew the session at the same time (M6). All of them get the same new token, and the
    /// session goes on. Previously, only one of them stayed signed in.
    /// </summary>
    [Fact]
    public async Task Parallel_refreshes_return_the_same_new_token()
    {
        // Arrange
        using HttpClient client = fixture.Factory.CreateClient();
        (int id, string email) = await AuthIntegrationFlows.RegisterUserAsync(client);
        UserId userId = new(id);
        string token = await AuthIntegrationFlows.LoginAndGetRefreshAsync(client, email, AuthIntegrationFlows.DEFAULT_PASSWORD);

        // Act
        string?[] newTokens = await Task.WhenAll(Enumerable.Range(0, 5).Select(_ => TryRefreshAsync(client, token)));

        // Assert
        string newToken = Assert.Single(newTokens.Distinct())!;
        Assert.NotEqual(token, newToken);
        Assert.Equal(2, await UseTokensAsync(tokens => tokens.CountAsync(t => t.UserId == userId)));
        Assert.NotNull(await TryRefreshAsync(client, newToken));
    }

    /// <summary>
    /// Tests that a refresh can be repeated if its response got lost (M6), e.g. because the page was reloaded.
    /// </summary>
    [Fact]
    public async Task Refresh_can_be_repeated_shortly_afterwards()
    {
        (HttpClient client, string firstToken, string secondToken) = await RefreshOnceAsync();

        Assert.Equal(secondToken, await TryRefreshAsync(client, firstToken));
        Assert.NotNull(await TryRefreshAsync(client, secondToken));
    }

    /// <summary>
    /// Tests that the session ends if a token is used again later than 30 seconds after it was replaced. It may have been
    /// stolen, so the successors must not work any more either.
    /// </summary>
    [Fact]
    public async Task Later_reuse_ends_the_session()
    {
        (HttpClient client, string firstToken, string secondToken) = await RefreshOnceAsync();
        await ChangeAsync(firstToken, revokedSecondsAgo: 31);

        Assert.Null(await TryRefreshAsync(client, firstToken));
        Assert.Null(await TryRefreshAsync(client, secondToken));
    }

    /// <summary>
    /// Tests that the session also ends if the token has expired in the meantime (M6). Previously, the expiry was checked
    /// first, so nobody noticed that a stolen token was used.
    /// </summary>
    [Fact]
    public async Task Later_reuse_of_an_expired_token_also_ends_the_session()
    {
        (HttpClient client, string firstToken, string secondToken) = await RefreshOnceAsync();
        await ChangeAsync(firstToken, revokedSecondsAgo: 31, isExpired: true);

        Assert.Null(await TryRefreshAsync(client, firstToken));
        Assert.Null(await TryRefreshAsync(client, secondToken));
    }

    /// <summary>
    /// Tests that a token cannot be used again once its successor has been used, even within the 30 seconds. The browser
    /// already had the new token, so the old one comes from somewhere else.
    /// </summary>
    [Fact]
    public async Task Reuse_after_the_successor_was_used_ends_the_session()
    {
        (HttpClient client, string firstToken, string secondToken) = await RefreshOnceAsync();
        string thirdToken = (await TryRefreshAsync(client, secondToken))!;

        Assert.Null(await TryRefreshAsync(client, firstToken));
        Assert.Null(await TryRefreshAsync(client, thirdToken));
    }

    /// <summary>
    /// Tests that signing out also prevents using the previous token again within the 30 seconds.
    /// </summary>
    [Fact]
    public async Task Reuse_after_signing_out_fails()
    {
        // Arrange
        (HttpClient client, string firstToken, string secondToken) = await RefreshOnceAsync();
        using HttpResponseMessage refreshed = await AuthIntegrationFlows.RefreshResponseAsync(client, secondToken);
        JsonElement session = await refreshed.Content.ReadFromJsonAsync<JsonElement>();

        // Act
        using HttpRequestMessage logout = new(HttpMethod.Post, "/api/v1/auth/logout")
        {
            Content = JsonContent.Create(new { refreshToken = session.GetProperty("refreshToken").GetString() }),
        };
        logout.Headers.Authorization = new AuthenticationHeaderValue("Bearer", session.GetProperty("accessToken").GetString());
        using HttpResponseMessage signedOut = await client.SendAsync(logout);

        // Assert
        Assert.Equal(HttpStatusCode.NoContent, signedOut.StatusCode);
        Assert.Null(await TryRefreshAsync(client, secondToken));
        Assert.Null(await TryRefreshAsync(client, firstToken));
    }

    private async Task<(HttpClient Client, string FirstToken, string SecondToken)> RefreshOnceAsync()
    {
        HttpClient client = fixture.Factory.CreateClient();
        (_, string email) = await AuthIntegrationFlows.RegisterUserAsync(client);
        string firstToken = await AuthIntegrationFlows.LoginAndGetRefreshAsync(client, email, AuthIntegrationFlows.DEFAULT_PASSWORD);
        return (client, firstToken, await AuthIntegrationFlows.RefreshAndGetNewRefreshAsync(client, firstToken));
    }

    /// <returns>The new refresh token, or null if the API rejected the old one.</returns>
    private static async Task<string?> TryRefreshAsync(HttpClient client, string refreshToken)
    {
        using HttpResponseMessage response = await AuthIntegrationFlows.RefreshResponseAsync(client, refreshToken);
        if (response.StatusCode == HttpStatusCode.Unauthorized)
            return null;

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        JsonElement body = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.NotEmpty(body.GetProperty("accessToken").GetString()!);
        return body.GetProperty("refreshToken").GetString();
    }

    private Task<int> ChangeAsync(string refreshToken, int revokedSecondsAgo, bool isExpired = false)
    {
        string hash = RefreshTokenHashUtility.Hash(refreshToken);
        DateTime now = DateTime.UtcNow;
        return UseTokensAsync(tokens => tokens.Where(token => token.TokenHash == hash).ExecuteUpdateAsync(setters => setters
            .SetProperty(token => token.RevokedAt, now.AddSeconds(-revokedSecondsAgo))
            .SetProperty(token => token.ExpiresAt, token => isExpired ? now.AddSeconds(-1) : token.ExpiresAt)));
    }

    private async Task<T> UseTokensAsync<T>(Func<DbSet<RefreshToken>, Task<T>> action)
    {
        await using AsyncServiceScope scope = fixture.Factory.Services.CreateAsyncScope();
        return await action(scope.ServiceProvider.GetRequiredService<HermesDbContext>().RefreshTokens);
    }
}

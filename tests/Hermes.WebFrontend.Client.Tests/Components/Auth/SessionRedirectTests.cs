using System.Net;
using Bunit;
using Bunit.TestDoubles;
using Hermes.WebFrontend.Client.Components.Auth;
using Hermes.WebFrontend.Client.Pages;
using Hermes.WebFrontend.Client.Tests.Infrastructure;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using Moq;
using Xunit;

namespace Hermes.WebFrontend.Client.Tests.Components.Auth;

/// <summary>
/// bUnit tests verifying where <see cref="RootRedirect"/> and <see cref="GlobalAuthGuard"/> send the user while the API is
/// not available (F22) and after the session has ended.
/// </summary>
public sealed class SessionRedirectTests : BunitContext
{
    private static readonly string _expiredToken = TestJwt.ExpiringIn(TimeSpan.FromMinutes(-5));

    private BunitNavigationManager Navigation => (BunitNavigationManager)Services.GetRequiredService<NavigationManager>();

    private FakeSessionApi AddSession(string? accessToken, HttpStatusCode? refreshStatusCode = null)
    {
        FakeSessionApi api = new(accessToken, accessToken is null ? null : "refresh-1");
        if (refreshStatusCode is { } statusCode)
            api.Respond = _ => Task.FromResult(new HttpResponseMessage(statusCode));

        Services.AddSingleton(api.Tokens);
        Services.AddSingleton(api.Session);
        return api;
    }

    /// <summary>
    /// Tests the start page: the user only has to sign in again if they are signed out, not during an outage.
    /// </summary>
    [Theory]
    [InlineData(true, HttpStatusCode.ServiceUnavailable, "/home")]
    [InlineData(true, HttpStatusCode.Unauthorized, "/login")]
    [InlineData(false, null, "/login")]
    public void RootRedirect_Should_OnlyShowLogin_When_SignedOut(bool hasTokens, HttpStatusCode? refreshStatusCode, string expectedPath)
    {
        // Arrange
        AddSession(hasTokens ? _expiredToken : null, refreshStatusCode);

        // Act
        IRenderedComponent<RootRedirect> component = Render<RootRedirect>();

        // Assert
        component.WaitForAssertion(() => Assert.EndsWith(expectedPath, Navigation.Uri));
    }

    /// <summary>
    /// Tests that an open page stays open during an outage, but the login page is shown once the API rejects the session.
    /// </summary>
    [Theory]
    [InlineData(HttpStatusCode.ServiceUnavailable, "/news-settings")]
    [InlineData(HttpStatusCode.Unauthorized, "/login")]
    public void GlobalAuthGuard_Should_OnlyLeavePage_When_SessionHasEnded(HttpStatusCode refreshStatusCode, string expectedPath)
    {
        // Arrange
        FakeSessionApi api = AddSession(_expiredToken, refreshStatusCode);
        Navigation.NavigateTo("/news-settings");

        // Act
        IRenderedComponent<GlobalAuthGuard> component = Render<GlobalAuthGuard>();

        // Assert
        component.WaitForAssertion(() => Assert.NotEmpty(api.SentRefreshTokens));
        component.WaitForAssertion(() => Assert.EndsWith(expectedPath, Navigation.Uri));
    }

    /// <summary>
    /// Tests that an unexpected error while checking the session does not sign the user out.
    /// </summary>
    [Fact]
    public void GlobalAuthGuard_Should_KeepTokens_When_CheckFailsUnexpectedly()
    {
        // Arrange
        FakeSessionApi api = AddSession(_expiredToken);
        api.Config.Setup(config => config["Session:IdleTimeoutDays"]).Throws(new InvalidOperationException("unexpected"));
        Navigation.NavigateTo("/news-settings");

        // Act
        IRenderedComponent<GlobalAuthGuard> component = Render<GlobalAuthGuard>();

        // Assert
        component.WaitForAssertion(() => api.Config.Verify(config => config["Session:IdleTimeoutDays"], Times.Once()));
        Assert.Equal(_expiredToken, api.Tokens.AccessToken);
        Assert.Equal("refresh-1", api.StoredRefreshToken);
        Assert.EndsWith("/news-settings", Navigation.Uri);
    }
}

using Bunit;
using Bunit.TestDoubles;
using Hermes.WebFrontend.Client.Components.Auth;
using Hermes.WebFrontend.Client.Model;
using Hermes.WebFrontend.Client.Pages;
using Hermes.WebFrontend.Client.Services.Auth;
using Hermes.WebFrontend.Client.Tests.Infrastructure;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.JSInterop;
using Xunit;

namespace Hermes.WebFrontend.Client.Tests.Components.Auth;

/// <summary>
/// bUnit tests verifying where <see cref="RootRedirect"/> and <see cref="RedirectToLogin"/> send users, and when
/// <see cref="SessionMonitor"/> restarts the app so that no data of the previous user remains (F13).
/// </summary>
public sealed class SessionRedirectTests : BunitContext
{
    private const string START_SCRIPT = "hermesSession.checkOnReturn";
    private const string RESTART = "hermesSession.restart";

    public SessionRedirectTests()
    {
        JSInterop.SetupVoid(START_SCRIPT, _ => true).SetVoidResult();
        JSInterop.SetupVoid(RESTART, _ => true).SetVoidResult();
    }

    private BunitNavigationManager Navigation => (BunitNavigationManager)Services.GetRequiredService<NavigationManager>();

    private FakeWebsite AddWebsite(SessionUserDto? user)
    {
        FakeWebsite website = new(user);
        Services.AddSingleton(website.Session);
        return website;
    }

    private async Task<FakeWebsite> RenderMonitorAsync(SessionUserDto? user, string path)
    {
        FakeWebsite website = AddWebsite(user);
        Navigation.NavigateTo(path);
        IRenderedComponent<SessionMonitor> monitor = Render<SessionMonitor>();
        await monitor.WaitForAssertionAsync(() => JSInterop.VerifyInvoke(START_SCRIPT));
        await website.Session.GetUserAsync();
        return website;
    }

    /// <summary>Checks which page was opened last, without restarting the app.</summary>
    private void AssertLastNavigation(string path)
    {
        NavigationHistory last = Navigation.History.First();
        Assert.Equal(new Uri(new Uri(Navigation.BaseUri), path), new Uri(new Uri(Navigation.BaseUri), last.Uri));
        Assert.False(last.Options.ForceLoad);
    }

    /// <summary>Checks that the script restarts the app with this page, or with the current one if there is none.</summary>
    private void AssertRestart(string? page) => Assert.Equal([page], JSInterop.VerifyInvoke(RESTART).Arguments);

    /// <summary>
    /// Tests that the start page leads to the login page only if nobody is signed in.
    /// </summary>
    [Theory]
    [InlineData(true, "/home")]
    [InlineData(false, "/login")]
    public void RootRedirect_Should_OnlyShowLogin_When_SignedOut(bool isSignedIn, string expectedPath)
    {
        // Arrange
        AddWebsite(isSignedIn ? FakeWebsite.Erika : null);

        // Act
        IRenderedComponent<RootRedirect> component = Render<RootRedirect>();

        // Assert
        component.WaitForAssertion(() => AssertLastNavigation(expectedPath));
    }

    /// <summary>
    /// Tests that the login page knows which page the user wanted to open (F15), including the query. The back button skips
    /// that page, because it would lead to the login page again.
    /// </summary>
    [Theory]
    [InlineData("/news-settings/new", "/login?returnUrl=%2Fnews-settings%2Fnew")]
    [InlineData("/feed?q=a&b=c", "/login?returnUrl=%2Ffeed%3Fq%3Da%26b%3Dc")]
    public void RedirectToLogin_Should_RememberPage(string path, string expectedPath)
    {
        // Arrange
        Navigation.NavigateTo(path);

        // Act
        Render<RedirectToLogin>();

        // Assert
        AssertLastNavigation(expectedPath);
        Assert.True(Navigation.History.First().Options.ReplaceHistoryEntry);
    }

    /// <summary>
    /// Tests that the app restarts with the login page after the session has ended.
    /// </summary>
    [Fact]
    public async Task SessionMonitor_Should_RestartWithLogin_When_SessionEnds()
    {
        // Arrange
        FakeWebsite website = await RenderMonitorAsync(FakeWebsite.Erika, "/user-settings");

        // Act
        await website.Session.TrySignOutAsync();

        // Assert
        AssertRestart("/login");
    }

    /// <summary>
    /// Tests that the app restarts on the same page if another user signed in in another tab (F4).
    /// </summary>
    [Fact]
    public async Task SessionMonitor_Should_RestartPage_When_AnotherUserSignsIn()
    {
        // Arrange
        FakeWebsite website = await RenderMonitorAsync(FakeWebsite.Erika, "/user-settings");
        website.User = new SessionUserDto(43, "Max");

        // Act
        await website.Session.CheckAsync();

        // Assert
        AssertRestart(null);
    }

    /// <summary>
    /// Tests that the app does not restart after signing in. There is no data of another user, and it would take longer.
    /// </summary>
    [Fact]
    public async Task SessionMonitor_Should_NotRestart_When_UserSignsIn()
    {
        // Arrange
        FakeWebsite website = await RenderMonitorAsync(user: null, "/login");

        // Act
        await website.Session.SignInAsync(new());

        // Assert
        JSInterop.VerifyNotInvoke(RESTART);
    }

    /// <summary>
    /// Tests that the script can call the session when the user returns to this tab.
    /// </summary>
    [Fact]
    public async Task SessionMonitor_Should_StartScriptWithSession()
    {
        // Act
        FakeWebsite website = await RenderMonitorAsync(FakeWebsite.Erika, "/home");

        // Assert
        object? argument = Assert.Single(JSInterop.VerifyInvoke(START_SCRIPT).Arguments);
        Assert.Same(website.Session, Assert.IsType<DotNetObjectReference<UserSession>>(argument).Value);
    }
}

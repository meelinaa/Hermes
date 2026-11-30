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
/// bUnit tests verifying where <see cref="RootRedirect"/> and <see cref="GlobalAuthGuard"/> send users, and when the app
/// restarts so that no data of the previous user remains (F13).
/// </summary>
public sealed class SessionRedirectTests : BunitContext
{
    private const string START_SCRIPT = "hermesSession.checkOnReturn";

    public SessionRedirectTests() => JSInterop.SetupVoid(START_SCRIPT, _ => true).SetVoidResult();

    private BunitNavigationManager Navigation => (BunitNavigationManager)Services.GetRequiredService<NavigationManager>();

    private FakeWebsite AddWebsite(SessionUserDto? user)
    {
        FakeWebsite website = new(user);
        Services.AddSingleton(website.Session);
        return website;
    }

    private async Task<FakeWebsite> RenderGuardAsync(SessionUserDto? user, string path)
    {
        FakeWebsite website = AddWebsite(user);
        Navigation.NavigateTo(path);
        IRenderedComponent<GlobalAuthGuard> guard = Render<GlobalAuthGuard>();
        await guard.WaitForAssertionAsync(() => JSInterop.VerifyInvoke(START_SCRIPT));
        await website.Session.GetUserAsync();
        return website;
    }

    /// <summary>Checks the last navigation and whether it restarted the app.</summary>
    private void AssertLastNavigation(string path, bool isRestart)
    {
        NavigationHistory last = Navigation.History.First();
        Assert.Equal(new Uri(new Uri(Navigation.BaseUri), path), new Uri(new Uri(Navigation.BaseUri), last.Uri));
        Assert.Equal(isRestart, last.Options.ForceLoad);
    }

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
        component.WaitForAssertion(() => AssertLastNavigation(expectedPath, isRestart: false));
    }

    /// <summary>
    /// Tests that only the public pages can be opened without signing in.
    /// </summary>
    [Theory]
    [InlineData("/news-settings", true, "/news-settings")]
    [InlineData("/news-settings", false, "/login")]
    [InlineData("/login", false, "/login")]
    [InlineData("/Register/", false, "/Register/")]
    [InlineData("/error", false, "/error")]
    public async Task GlobalAuthGuard_Should_OnlyAllowPublicPages_When_SignedOut(string path, bool isSignedIn, string expectedPath)
    {
        // Act
        await RenderGuardAsync(isSignedIn ? FakeWebsite.Erika : null, path);

        // Assert
        AssertLastNavigation(expectedPath, isRestart: false);
    }

    /// <summary>
    /// Tests that this also applies to pages that are opened later.
    /// </summary>
    [Fact]
    public async Task GlobalAuthGuard_Should_CheckEveryPage()
    {
        // Arrange
        await RenderGuardAsync(user: null, "/login");

        // Act
        Navigation.NavigateTo("/user-settings");

        // Assert
        AssertLastNavigation("/login", isRestart: false);
    }

    /// <summary>
    /// Tests that the app restarts with the login page after the session has ended.
    /// </summary>
    [Fact]
    public async Task GlobalAuthGuard_Should_RestartWithLogin_When_SessionEnds()
    {
        // Arrange
        FakeWebsite website = await RenderGuardAsync(FakeWebsite.Erika, "/user-settings");

        // Act
        await website.Session.TrySignOutAsync();

        // Assert
        AssertLastNavigation("/login", isRestart: true);
    }

    /// <summary>
    /// Tests that the app restarts on the same page if another user signed in in another tab (F4).
    /// </summary>
    [Fact]
    public async Task GlobalAuthGuard_Should_RestartPage_When_AnotherUserSignsIn()
    {
        // Arrange
        FakeWebsite website = await RenderGuardAsync(FakeWebsite.Erika, "/user-settings");
        website.User = new SessionUserDto(43, "Max");

        // Act
        await website.Session.CheckAsync();

        // Assert
        AssertLastNavigation("/user-settings", isRestart: true);
    }

    /// <summary>
    /// Tests that the app does not restart after signing in. There is no data of another user, and it would take longer.
    /// </summary>
    [Fact]
    public async Task GlobalAuthGuard_Should_NotRestart_When_UserSignsIn()
    {
        // Arrange
        FakeWebsite website = await RenderGuardAsync(user: null, "/login");

        // Act
        await website.Session.SignInAsync(new());

        // Assert
        AssertLastNavigation("/login", isRestart: false);
    }

    /// <summary>
    /// Tests that the script can call the session when the user returns to this tab.
    /// </summary>
    [Fact]
    public async Task GlobalAuthGuard_Should_StartScriptWithSession()
    {
        // Act
        FakeWebsite website = await RenderGuardAsync(FakeWebsite.Erika, "/home");

        // Assert
        object? argument = Assert.Single(JSInterop.VerifyInvoke(START_SCRIPT).Arguments);
        Assert.Same(website.Session, Assert.IsType<DotNetObjectReference<UserSession>>(argument).Value);
    }
}

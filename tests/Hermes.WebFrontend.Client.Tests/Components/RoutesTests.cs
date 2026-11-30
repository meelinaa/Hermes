using Bunit;
using Hermes.WebFrontend.Client.Tests.Infrastructure;
using Hermes.WebFrontend.Client.Tests.WebHost;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Hermes.WebFrontend.Client.Tests.Components;

/// <summary>
/// bUnit tests verifying which page the whole app shows (F15).
/// </summary>
public sealed class RoutesTests : BunitContext, IAsyncLifetime
{
    private readonly FakeWebsite _website = new();

    /// <summary>All protected pages, found by their route, so new ones are included automatically.</summary>
    public static TheoryData<string> ProtectedPages => [.. WebHostPageTests.GetRoutes(onlyProtected: true)];

    public RoutesTests()
    {
        JSInterop.Mode = JSRuntimeMode.Loose;
        Services.AddHermesClientServices(new Uri("http://localhost/"));
        Services.AddSingleton(_website.Session);
        Services.ConfigureHttpClientDefaults(client => client.ConfigurePrimaryHttpMessageHandler(() => _website));

        // Really checks who is signed in. bUnit's own service only throws an exception.
        Services.AddTransient<IAuthorizationService, DefaultAuthorizationService>();
    }

    private NavigationManager Navigation => Services.GetRequiredService<NavigationManager>();

    private IRenderedComponent<Routes> Open(string path)
    {
        Navigation.NavigateTo(path);
        return Render<Routes>();
    }

    Task IAsyncLifetime.InitializeAsync() => Task.CompletedTask;

    /// <summary>One of the view models can only be disposed asynchronously.</summary>
    Task IAsyncLifetime.DisposeAsync() => DisposeAsync().AsTask();

    /// <summary>
    /// Tests that exactly these pages can be opened without signing in. All others need [Authorize].
    /// </summary>
    [Fact]
    public void Only_expected_pages_are_public() =>
        Assert.Equal(
            ["/", "/login", "/not-found", "/register"],
            WebHostPageTests.GetRoutes(onlyProtected: false)
                .Except(WebHostPageTests.GetRoutes(onlyProtected: true))
                .Order(StringComparer.Ordinal));

    /// <summary>
    /// Tests that all other pages show the login page if nobody is signed in.
    /// </summary>
    [Theory]
    [MemberData(nameof(ProtectedPages))]
    public void Protected_pages_lead_to_the_login_page(string path)
    {
        // Act
        IRenderedComponent<Routes> app = Open(path);

        // Assert
        app.WaitForElement("#login-email");
        Assert.Equal($"login?returnUrl={Uri.EscapeDataString(path)}", Navigation.ToBaseRelativePath(Navigation.Uri));
    }

    /// <summary>
    /// Tests that users who are already signed in get to the page they wanted to open, e.g. after signing in in another tab.
    /// </summary>
    [Fact]
    public void Login_page_leads_to_the_requested_page_if_already_signed_in()
    {
        // Arrange
        _website.User = FakeWebsite.Erika;

        // Act
        IRenderedComponent<Routes> app = Open("/login?returnUrl=%2Fuser-settings");

        // Assert
        app.WaitForElement(".hermes-top-nav");
        Assert.Equal("user-settings", Navigation.ToBaseRelativePath(Navigation.Uri));
    }

    /// <summary>
    /// Tests that only signed-in users see the navigation. For others, it would only lead to the login page.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Only_signed_in_users_see_the_navigation(bool isSignedIn)
    {
        // Arrange
        _website.User = isSignedIn ? FakeWebsite.Erika : null;

        // Act
        IRenderedComponent<Routes> app = Open("/unknown");

        // Assert
        app.WaitForAssertion(() => Assert.Equal(isSignedIn ? 1 : 0, app.FindAll(".hermes-top-nav").Count));
        Assert.Equal("404 — Seite nicht gefunden", app.Find("h1").TextContent);
    }

    /// <summary>
    /// Tests that the requested page opens on its own after a short failure (F25), e.g. because the network has changed.
    /// </summary>
    [Fact]
    public void Requested_page_opens_after_a_failure()
    {
        // Arrange
        _website.User = FakeWebsite.Erika;
        _website.Fail("offline", times: 1);

        // Act
        IRenderedComponent<Routes> app = Open("/user-settings");

        // Assert
        app.WaitForElement(".hermes-top-nav");
        Assert.Equal("user-settings", Navigation.ToBaseRelativePath(Navigation.Uri));
    }

    /// <summary>
    /// Tests that there is only a hint until the app knows who is signed in. Blazor's default text is English.
    /// </summary>
    [Fact]
    public void Only_a_hint_is_shown_until_the_app_knows_who_is_signed_in()
    {
        // Arrange
        _website.Respond = () => new TaskCompletionSource<HttpResponseMessage>().Task;

        // Act
        IRenderedComponent<Routes> app = Open("/home");

        // Assert
        Assert.Equal("Verbindung zu Hermes wird hergestellt …", app.Find(".app-home-root").TextContent.Trim());
    }
}

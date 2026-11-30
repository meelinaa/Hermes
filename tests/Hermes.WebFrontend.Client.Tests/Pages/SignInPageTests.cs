using AngleSharp.Dom;
using Bunit;
using Hermes.WebFrontend.Client.Pages;
using Hermes.WebFrontend.Client.Tests.Infrastructure;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Hermes.WebFrontend.Client.Tests.Pages;

/// <summary>
/// bUnit tests verifying how the pages for signing in and registering handle passwords.
/// </summary>
public sealed class SignInPageTests : BunitContext
{
    public SignInPageTests()
    {
        JSInterop.Mode = JSRuntimeMode.Loose;
        FakeWebsite website = new();
        Services.AddHermesClientServices(new Uri("http://localhost/"));
        Services.AddSingleton(website.Session);
        Services.ConfigureHttpClientDefaults(client => client.ConfigurePrimaryHttpMessageHandler(() => website));
    }

    /// <summary>
    /// Tests that users can check their password on both pages.
    /// </summary>
    [Fact]
    public void Password_Should_OnlyBeVisible_When_Requested()
    {
        AssertPasswordCanBeShown(Render<Login>(), "#login-pass");
        AssertPasswordCanBeShown(Render<Register>(), "#reg-password");
    }

    /// <summary>
    /// Tests that the password is forgotten when the page is closed (F17). It used to be still there when somebody opened
    /// the page again.
    /// </summary>
    [Fact]
    public async Task Password_Should_BeForgotten_When_PageIsClosed()
    {
        await AssertPasswordIsForgottenAsync<Login>("#login-pass");
        await AssertPasswordIsForgottenAsync<Register>("#reg-password");
    }

    private static void AssertPasswordCanBeShown<TPage>(IRenderedComponent<TPage> page, string password) where TPage : IComponent
    {
        Assert.Equal("password", page.Find(password).GetAttribute("type"));

        page.Find(".password-toggle").Click();
        IElement button = page.Find(".password-toggle");
        Assert.Equal(
            ("text", "true", "Passwort verbergen"),
            (page.Find(password).GetAttribute("type"), button.GetAttribute("aria-pressed"), button.GetAttribute("aria-label")));

        button.Click();
        Assert.Equal("password", page.Find(password).GetAttribute("type"));
    }

    private async Task AssertPasswordIsForgottenAsync<TPage>(string password) where TPage : IComponent
    {
        Render<TPage>().Find(password).Input("secret");

        await DisposeComponentsAsync();

        Assert.Equal("", Render<TPage>().Find(password).GetAttribute("value"));
    }
}

using Bunit;
using Hermes.WebFrontend.Client.Layout;
using Hermes.WebFrontend.Client.Services.Navigation;
using Hermes.WebFrontend.Client.Services.Notifications;
using Hermes.WebFrontend.Client.Services.Theme;
using Hermes.WebFrontend.Client.Tests.Infrastructure;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;
using Xunit;

namespace Hermes.WebFrontend.Client.Tests.Layout;

/// <summary>
/// The burger menu covers the top of the page. Going on in the page closes it, so the user never works in fields that they
/// cannot see.
/// </summary>
public sealed class AppHomeLayoutTests : BunitContext
{
    private readonly NavigationMenu _menu = new();

    public AppHomeLayoutTests()
    {
        JSInterop.Mode = JSRuntimeMode.Loose;
        AddAuthorization().SetAuthorized("Erika");
        Services.AddSingleton(_menu);
        Services.AddSingleton(new FakeWebsite(FakeWebsite.Erika).Session);
        Services.AddSingleton<IToastNotificationService>(new ToastNotificationService(new FakeTimeProvider()));
        Services.AddSingleton<IThemeService>(new ThemeService(JSInterop.JSRuntime));
    }

    [Fact]
    public void Focus_in_page_Should_CloseMenu()
    {
        // Arrange
        IRenderedComponent<AppHomeLayout> layout = RenderLayout();
        layout.Find(".hermes-top-nav__burger").Click();
        Assert.True(_menu.IsOpen);

        // Act: e.g. Tab after the last link of the menu
        layout.Find("main input").FocusIn();

        // Assert
        Assert.False(_menu.IsOpen);
        Assert.Equal("false", layout.Find(".hermes-top-nav__burger").GetAttribute("aria-expanded"));
    }

    [Fact]
    public void Click_in_page_Should_CloseMenu()
    {
        // Arrange
        IRenderedComponent<AppHomeLayout> layout = RenderLayout();
        layout.Find(".hermes-top-nav__burger").Click();

        // Act
        layout.Find("main p").Click();

        // Assert
        Assert.False(_menu.IsOpen);
    }

    private IRenderedComponent<AppHomeLayout> RenderLayout() =>
        Render<AppHomeLayout>(parameters => parameters.Add(
            layout => layout.Body,
            (RenderFragment)(builder => builder.AddMarkupContent(0, "<p>Seite</p><input id=\"field\" />"))));
}

using Bunit;
using Hermes.WebFrontend.Client.Components;
using Hermes.WebFrontend.Client.Services.Navigation;
using Hermes.WebFrontend.Client.Services.Notifications;
using Hermes.WebFrontend.Client.Services.Theme;
using Hermes.WebFrontend.Client.Tests.Infrastructure;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using Moq;
using Xunit;

namespace Hermes.WebFrontend.Client.Tests.Components;

/// <summary>
/// bUnit tests verifying the sign-out button in <see cref="HermesTopNavigation"/>.
/// </summary>
public sealed class HermesTopNavigationTests : BunitContext
{
    private readonly FakeWebsite _website = new(FakeWebsite.Erika);
    private readonly Mock<IToastNotificationService> _toasts = new();

    public HermesTopNavigationTests()
    {
        JSInterop.Mode = JSRuntimeMode.Loose;
        Services.AddSingleton(_website.Session);
        Services.AddSingleton(_toasts.Object);
        Services.AddSingleton<IThemeService>(new ThemeService(JSInterop.JSRuntime));
        Services.AddScoped<NavigationMenu>();
    }

    /// <summary>
    /// Tests that the button only ends the session on this device (H8).
    /// </summary>
    [Fact]
    public async Task Button_Should_SignOutOnThisDevice()
    {
        // Arrange
        IRenderedComponent<HermesTopNavigation> component = Render<HermesTopNavigation>();

        // Act
        await component.Find(".hermes-top-nav__logout").ClickAsync();

        // Assert
        Assert.Equal(["DELETE /session"], _website.Requests);
        _toasts.VerifyNoOtherCalls();
    }

    /// <summary>
    /// Tests that the user learns that they are still signed in and can try again.
    /// </summary>
    [Fact]
    public async Task Error_Should_BeShown_When_SigningOutFails()
    {
        // Arrange
        _website.Fail("offline");
        IRenderedComponent<HermesTopNavigation> component = Render<HermesTopNavigation>();

        // Act
        await component.Find(".hermes-top-nav__logout").ClickAsync();

        // Assert
        _toasts.Verify(
            toasts => toasts.ShowError("Das Abmelden hat nicht geklappt. Bitte versuche es noch einmal.", "Abmelden"),
            Times.Once);
        Assert.False(component.Find(".hermes-top-nav__logout").HasAttribute("disabled"));
    }

    /// <summary>
    /// On small screens, the burger button opens and closes the menu. Screen readers hear whether it is open.
    /// </summary>
    [Fact]
    public void Burger_Should_OpenAndCloseMenu()
    {
        // Arrange
        IRenderedComponent<HermesTopNavigation> component = Render<HermesTopNavigation>();
        AngleSharp.Dom.IElement burger = component.Find(".hermes-top-nav__burger");
        Assert.Equal(("false", "Menü öffnen", "hermes-top-nav-panel"),
            (burger.GetAttribute("aria-expanded"), burger.GetAttribute("aria-label"), burger.GetAttribute("aria-controls")));
        Assert.NotNull(component.Find("#hermes-top-nav-panel nav a[href='/news-settings']"));

        // Act & Assert
        component.Find(".hermes-top-nav__burger").Click();
        Assert.Equal(("true", "Menü schließen"), MenuState(component));

        component.Find(".hermes-top-nav__burger").Click();
        Assert.Equal(("false", "Menü öffnen"), MenuState(component));
    }

    /// <summary>
    /// Like a dialog, Escape closes the menu, and the keyboard continues at the button.
    /// </summary>
    [Fact]
    public async Task Escape_Should_CloseMenu_AndFocusButton()
    {
        // Arrange
        IRenderedComponent<HermesTopNavigation> component = Render<HermesTopNavigation>();
        await component.Find("header").KeyDownAsync(new KeyboardEventArgs { Key = "Escape" });
        JSInterop.VerifyNotInvoke("Blazor._internal.domWrapper.focus");
        component.Find(".hermes-top-nav__burger").Click();

        // Act & Assert: other keys keep it open
        await component.Find("header").KeyDownAsync(new KeyboardEventArgs { Key = "Enter" });
        Assert.Equal(("true", "Menü schließen"), MenuState(component));

        await component.Find("header").KeyDownAsync(new KeyboardEventArgs { Key = "Escape" });
        Assert.Equal(("false", "Menü öffnen"), MenuState(component));
        JSInterop.VerifyFocusAsyncInvoke();
    }

    /// <summary>
    /// After choosing a link, the menu closes, so it does not cover the new page.
    /// </summary>
    [Fact]
    public void Menu_Should_Close_When_PageChanges()
    {
        // Arrange
        IRenderedComponent<HermesTopNavigation> component = Render<HermesTopNavigation>();
        component.Find(".hermes-top-nav__burger").Click();

        // Act
        Services.GetRequiredService<NavigationManager>().NavigateTo("/feed");

        // Assert
        component.WaitForAssertion(() => Assert.Equal(("false", "Menü öffnen"), MenuState(component)));
    }

    private static (string?, string?) MenuState(IRenderedComponent<HermesTopNavigation> component)
    {
        AngleSharp.Dom.IElement burger = component.Find(".hermes-top-nav__burger");
        bool open = component.Find("header").ClassList.Contains("hermes-top-nav--open");
        Assert.Equal(burger.GetAttribute("aria-expanded") == "true", open);
        return (burger.GetAttribute("aria-expanded"), burger.GetAttribute("aria-label"));
    }
}

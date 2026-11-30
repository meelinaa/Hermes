using Bunit;
using Hermes.WebFrontend.Client.Components;
using Hermes.WebFrontend.Client.Services.Notifications;
using Hermes.WebFrontend.Client.Services.Theme;
using Hermes.WebFrontend.Client.Tests.Infrastructure;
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
            toasts => toasts.ShowError("Das Abmelden hat nicht geklappt. Bitte versuche es noch einmal.", "Abmelden", It.IsAny<int>()),
            Times.Once);
        Assert.False(component.Find(".hermes-top-nav__logout").HasAttribute("disabled"));
    }
}

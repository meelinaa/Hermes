using AngleSharp.Dom;
using Bunit;
using Hermes.WebFrontend.Client.Components.Notifications;
using Hermes.WebFrontend.Client.Services.Notifications;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;
using Xunit;

namespace Hermes.WebFrontend.Client.Tests.Components.Notifications;

/// <summary>
/// bUnit tests verifying how <see cref="ToastContainer"/> shows messages, and that they stay while the user reads them. The
/// browser tests verify that they do not cover the navigation.
/// </summary>
public sealed class ToastContainerTests : BunitContext
{
    private readonly FakeTimeProvider _time = new();
    private readonly ToastNotificationService _toasts;

    public ToastContainerTests()
    {
        _toasts = new ToastNotificationService(_time);
        Services.AddSingleton<IToastNotificationService>(_toasts);
    }

    [Fact]
    public void Messages_Should_AppearAndDisappear()
    {
        // Arrange
        IRenderedComponent<ToastContainer> container = Render<ToastContainer>();
        Assert.Empty(container.FindAll(".toast-item"));

        // Act & Assert: show
        _toasts.ShowSuccess("Profil gespeichert!", "Erfolg");
        IElement toast = container.WaitForElement(".toast-item--success");
        Assert.Equal(
            ("Erfolg", "Profil gespeichert!"),
            (toast.QuerySelector(".toast-item__title")?.TextContent, toast.QuerySelector(".toast-item__message")?.TextContent));

        // Act & Assert: close
        container.Find(".toast-item__close").Click();
        Assert.Empty(container.FindAll(".toast-item"));
    }

    /// <summary>
    /// Tests that screen readers read each message once and do not interrupt the user (A11Y-6). Each message used to be an
    /// alert inside another live region, so it was read twice.
    /// </summary>
    [Fact]
    public void Messages_Should_BeInOneLiveRegion()
    {
        // Arrange
        _toasts.ShowError("Reason");

        // Act
        IRenderedComponent<ToastContainer> container = Render<ToastContainer>();

        // Assert
        IElement region = Assert.Single(container.FindAll("[aria-live], [role=alert], [role=status], [role=log]"));
        Assert.Equal(("polite", "log", "Meldungen"), (region.GetAttribute("aria-live"), region.GetAttribute("role"), region.GetAttribute("aria-label")));
        Assert.False(region.HasAttribute("aria-atomic"));
        Assert.Equal("Reason", region.QuerySelector(".toast-item__message")?.TextContent);
    }

    /// <summary>
    /// Tests that messages stay while the mouse or the focus is on one of them.
    /// </summary>
    [Fact]
    public void Messages_Should_Stay_While_UserReadsThem()
    {
        // Arrange
        IRenderedComponent<ToastContainer> container = Render<ToastContainer>();
        _toasts.ShowInfo("Text");

        // Act & Assert: first the mouse, then the focus
        TriggerMouse(container, "onmouseenter");
        AssertStays();
        container.Find(".toast-container").FocusIn();
        TriggerMouse(container, "onmouseleave");
        AssertStays();

        // Act & Assert: neither
        container.Find(".toast-container").FocusOut();
        AssertDisappears();

        void AssertStays()
        {
            _time.Advance(TimeSpan.FromHours(1));
            Assert.Single(_toasts.Toasts);
        }
    }

    /// <summary>
    /// Tests that the remaining messages disappear after the user has closed one with the keyboard. Browsers do not always
    /// report that the focus has left an element that was removed.
    /// </summary>
    [Fact]
    public void Messages_Should_Disappear_After_UserClosedOne()
    {
        // Arrange
        IRenderedComponent<ToastContainer> container = Render<ToastContainer>();
        _toasts.ShowInfo("First");
        _toasts.ShowInfo("Second");
        container.Find(".toast-container").FocusIn();

        // Act
        container.Find(".toast-item__close").Click();

        // Assert
        AssertDisappears();
    }

    /// <summary>
    /// Tests that new messages disappear after the user has closed all others with the mouse. Also here, browsers do not
    /// always report that the mouse has left.
    /// </summary>
    [Fact]
    public void Messages_Should_Disappear_After_UserClosedAll()
    {
        // Arrange
        IRenderedComponent<ToastContainer> container = Render<ToastContainer>();
        _toasts.ShowInfo("First");
        TriggerMouse(container, "onmouseenter");

        // Act
        container.Find(".toast-item__close").Click();
        _toasts.ShowInfo("Second");

        // Assert
        AssertDisappears();
    }

    /// <summary>
    /// Tests that messages disappear if another layout opens while the mouse is on one of them, e.g. after signing in.
    /// </summary>
    [Fact]
    public async Task Messages_Should_Disappear_After_LayoutWasClosed()
    {
        // Arrange
        IRenderedComponent<ToastContainer> container = Render<ToastContainer>();
        _toasts.ShowInfo("Text");
        TriggerMouse(container, "onmouseenter");

        // Act
        await DisposeComponentsAsync();

        // Assert
        AssertDisappears();
    }

    private static void TriggerMouse(IRenderedComponent<ToastContainer> container, string eventName) =>
        container.Find(".toast-container").TriggerEvent(eventName, new MouseEventArgs());

    private void AssertDisappears()
    {
        Assert.Single(_toasts.Toasts);
        _time.Advance(ToastNotificationService.DisplayTime);
        Assert.Empty(_toasts.Toasts);
    }
}

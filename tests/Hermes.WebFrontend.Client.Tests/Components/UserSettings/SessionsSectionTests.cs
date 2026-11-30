using System.Net;
using Bunit;
using Hermes.WebFrontend.Client.Components.UserSettings;
using Hermes.WebFrontend.Client.Services.Api;
using Hermes.WebFrontend.Client.Services.Notifications;
using Hermes.WebFrontend.Client.Services.User;
using Hermes.WebFrontend.Client.Tests.Infrastructure;
using Hermes.WebFrontend.Client.ViewModels;
using Moq;
using Xunit;

namespace Hermes.WebFrontend.Client.Tests.Components.UserSettings;

/// <summary>
/// bUnit tests verifying the "sign out on all devices" button in <see cref="SessionsSection"/> together with its view model.
/// </summary>
public sealed class SessionsSectionTests : BunitContext
{
    private readonly TaskCompletionSource<HttpStatusCode> _response = new();
    private readonly FakeWebsite _website = new(FakeWebsite.Erika);

    private (IRenderedComponent<SessionsSection> Component, UserSettingsViewModel Model) RenderSection()
    {
        // The website responds as soon as the test provides the status code.
        _website.Respond = async () => new HttpResponseMessage(await _response.Task);
        UserSettingsViewModel model = new(
            Mock.Of<IUserApiClient>(), _website.Session, new UserProfileRefreshStore(), Mock.Of<IToastNotificationService>(), TimeProvider.System);

        IRenderedComponent<SessionsSection> component = Render<SessionsSection>(parameters => parameters.Add(section => section.Model, model));
        model.StateChanged += () => component.InvokeAsync(() => component.Render());
        return (component, model);
    }

    /// <summary>
    /// Tests that the button is disabled while the request is running, and a second call is ignored.
    /// </summary>
    [Fact]
    public async Task Button_Should_BeDisabled_While_RequestIsRunning()
    {
        // Arrange
        (IRenderedComponent<SessionsSection> component, UserSettingsViewModel model) = RenderSection();
        Assert.False(component.Find("button").HasAttribute("disabled"));

        // Act
        Task click = component.Find("button").ClickAsync();
        component.WaitForAssertion(() => Assert.True(component.Find("button").HasAttribute("disabled")));
        Assert.Equal("Wird abgemeldet…", component.Find("button").TextContent.Trim());
        await model.SignOutEverywhereAsync();
        _response.SetResult(HttpStatusCode.NoContent);
        await click;

        // Assert
        Assert.Equal(["DELETE /session/all"], _website.Requests);
        component.WaitForAssertion(() => Assert.False(component.Find("button").HasAttribute("disabled")));
        Assert.Empty(component.FindAll("[role='alert']"));
    }

    /// <summary>
    /// Tests that a failure is announced, and the button can be used again.
    /// </summary>
    [Fact]
    public async Task Error_Should_BeShown_When_RequestFails()
    {
        // Arrange
        (IRenderedComponent<SessionsSection> component, _) = RenderSection();
        _response.SetResult(HttpStatusCode.ServiceUnavailable);

        // Act
        await component.Find("button").ClickAsync();

        // Assert
        component.WaitForAssertion(() =>
            Assert.Equal("Das Abmelden hat nicht geklappt. Bitte versuche es noch einmal.", component.Find("[role='alert']").TextContent));
        Assert.Equal("Auf allen Geräten abmelden", component.Find("button").TextContent.Trim());
        Assert.False(component.Find("button").HasAttribute("disabled"));
    }
}

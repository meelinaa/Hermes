namespace Hermes.WebFrontend.Client.Tests.Components.UserSettings;

/// <summary>
/// bUnit tests verifying the button for signing out on the profile page.
/// </summary>
public sealed class SignOutButtonTests : BunitContext
{
    private readonly FakeWebsite _website = new(FakeWebsite.Erika);
    private readonly Mock<IToastNotificationService> _toasts = new();

    public SignOutButtonTests()
    {
        Services.AddSingleton(_website.Session);
        Services.AddSingleton(_toasts.Object);
    }

    /// <summary>
    /// Tests that the button only ends the session on this device (H8).
    /// </summary>
    [Fact]
    public async Task Button_Should_SignOutOnThisDevice()
    {
        // Arrange
        IRenderedComponent<SignOutButton> component = Render<SignOutButton>();

        // Act
        await component.Find("button").ClickAsync();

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
        IRenderedComponent<SignOutButton> component = Render<SignOutButton>();

        // Act
        await component.Find("button").ClickAsync();

        // Assert
        _toasts.Verify(
            toasts => toasts.ShowError("Das Abmelden hat nicht geklappt. Bitte versuche es noch einmal.", "Abmelden"),
            Times.Once);
        Assert.False(component.Find("button").HasAttribute("disabled"));
    }
}

using System.Net;
using System.Net.Http.Json;
using Hermes.WebFrontend.Client.Services.Notifications;
using Hermes.WebFrontend.Client.Tests.Infrastructure;
using Hermes.WebFrontend.Client.ViewModels;
using Moq;
using Xunit;

namespace Hermes.WebFrontend.Client.Tests.ViewModels;

/// <summary>
/// Unit tests verifying state management and execution flows in <see cref="LoginViewModel"/>.
/// </summary>
public sealed class LoginViewModelTests
{
    private readonly FakeWebsite _website = new();
    private readonly TestNavigationManager _navManager = new();
    private readonly Mock<IToastNotificationService> _toastMock = new();

    private LoginViewModel CreateSut() => new(_website.Session, _navManager, _toastMock.Object);

    [Theory]
    [InlineData(true, "http://localhost/home")]
    [InlineData(false, "http://localhost/")]
    public async Task InitializeAsync_Should_OnlyRedirectToHome_When_SignedIn(bool isSignedIn, string expectedUri)
    {
        // Arrange
        _website.User = isSignedIn ? FakeWebsite.Erika : null;
        LoginViewModel sut = CreateSut();

        // Act
        await sut.InitializeAsync();

        // Assert
        Assert.Equal(expectedUri, _navManager.Uri);
    }

    [Fact]
    public void TogglePasswordVisibility_Should_InvertVisibility()
    {
        // Arrange
        LoginViewModel sut = CreateSut();
        Assert.False(sut.ShowLoginPassword);

        // Act & Assert
        sut.TogglePasswordVisibility();
        Assert.True(sut.ShowLoginPassword);
        sut.TogglePasswordVisibility();
        Assert.False(sut.ShowLoginPassword);
    }

    [Theory]
    [InlineData("", "Secret123!")]
    [InlineData("user", "")]
    [InlineData("   ", "   ")]
    public async Task LoginAsync_Should_FailValidation_When_CredentialsIncomplete(string username, string password)
    {
        // Arrange
        LoginViewModel sut = CreateSut();
        sut.UserName = username;
        sut.Password = password;

        // Act
        bool success = await sut.LoginAsync();

        // Assert
        Assert.False(success);
        Assert.Equal("Bitte Benutzername und Passwort eingeben.", sut.LoginError);
        Assert.False(sut.IsBusy);
        Assert.Empty(_website.Requests);
    }

    [Fact]
    public async Task LoginAsync_Should_SetError_When_ApiFails()
    {
        // Arrange
        LoginViewModel sut = CreateSut();
        sut.UserName = "tester";
        sut.Password = "wrongpass";

        _website.Respond = () => Task.FromResult(new HttpResponseMessage(HttpStatusCode.Unauthorized)
        {
            Content = JsonContent.Create(new { detail = "Benutzername oder Passwort ist falsch." }),
        });

        // Act
        bool success = await sut.LoginAsync();

        // Assert
        Assert.False(success);
        Assert.Equal("Benutzername oder Passwort ist falsch.", sut.LoginError);
        Assert.False(sut.IsBusy);
    }

    [Fact]
    public async Task LoginAsync_Should_SignInAndRedirect_When_Successful()
    {
        // Arrange
        LoginViewModel sut = CreateSut();
        sut.UserName = " validuser ";
        sut.Password = "Secret123!";

        // Act
        bool success = await sut.LoginAsync();

        // Assert
        Assert.True(success);
        Assert.Null(sut.LoginError);
        Assert.Equal("http://localhost/home", _navManager.Uri);
        Assert.Equal(["""POST /session {"nameOrEmail":"validuser","password":"Secret123!"}"""], _website.Requests);
        _toastMock.Verify(t => t.ShowSuccess("Erfolgreich angemeldet. Willkommen zurück!", "Login", 4000), Times.Once);
    }
}

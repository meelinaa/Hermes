using System.Net;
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
    [InlineData(true, null, "http://localhost/home")]
    [InlineData(true, "/feed", "http://localhost/feed")]
    [InlineData(false, "/feed", "http://localhost/")]
    public async Task InitializeAsync_Should_OnlyOpenNextPage_When_SignedIn(bool isSignedIn, string? returnUrl, string expectedUri)
    {
        // Arrange
        _website.User = isSignedIn ? FakeWebsite.Erika : null;
        LoginViewModel sut = CreateSut();
        sut.ReturnUrl = returnUrl;

        // Act
        await sut.InitializeAsync();

        // Assert
        Assert.Equal(expectedUri, _navManager.Uri);
    }

    /// <summary>
    /// Tests that the user gets to the page they wanted to open (F15), but never to another website. Browsers treat
    /// backslashes like slashes and ignore tabs, so they would open "attacker.test" for the first two addresses with this
    /// name. For .NET, these are paths. The result must be a complete address, so they are paths for browsers as well.
    /// </summary>
    [Theory]
    [InlineData("/news-settings/new?a=b#c", "http://localhost/news-settings/new?a=b#c")]
    [InlineData("http://localhost/feed", "http://localhost/feed")]
    [InlineData("/\\attacker.test", "http://localhost//attacker.test")]
    [InlineData("/\t/attacker.test", "http://localhost/%09/attacker.test")]
    [InlineData("/.//attacker.test", "http://localhost//attacker.test")]
    [InlineData("//attacker.test", "/home")]
    [InlineData("\\\\attacker.test", "/home")]
    [InlineData("https://attacker.test/login", "/home")]
    [InlineData("http://localhost@attacker.test", "/home")]
    [InlineData("http://localhost.attacker.test", "/home")]
    [InlineData("http://localhost:81/feed", "/home")]
    [InlineData("javascript:alert(1)", "/home")]
    [InlineData(null, "/home")]
    public async Task LoginAsync_Should_OnlyOpenPagesOfThisWebsite(string? returnUrl, string expectedAddress)
    {
        // Arrange
        LoginViewModel sut = CreateSut();
        sut.Email = "user@example.com";
        sut.Password = "Secret123!";
        sut.ReturnUrl = returnUrl;

        // Act
        await sut.LoginAsync();

        // Assert
        Assert.Equal((expectedAddress, true), (_navManager.LastNavigatedUri, _navManager.LastReplace));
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
    [InlineData("user@example.com", "")]
    [InlineData("   ", "   ")]
    [InlineData("Erika", "Secret123!")]
    public async Task LoginAsync_Should_FailValidation_When_CredentialsIncomplete(string email, string password)
    {
        // Arrange
        LoginViewModel sut = CreateSut();
        sut.Email = email;
        sut.Password = password;

        // Act
        bool success = await sut.LoginAsync();

        // Assert
        Assert.False(success);
        Assert.Equal("Bitte gib deine E-Mail-Adresse und dein Passwort ein.", sut.LoginError);
        Assert.False(sut.IsBusy);
        Assert.Empty(_website.Requests);
    }

    [Fact]
    public async Task LoginAsync_Should_SetError_When_ApiFails()
    {
        // Arrange
        LoginViewModel sut = CreateSut();
        sut.Email = "tester@example.com";
        sut.Password = "wrongpass";

        _website.Respond = () => Task.FromResult(new HttpResponseMessage(HttpStatusCode.Unauthorized));

        // Act
        bool success = await sut.LoginAsync();

        // Assert
        Assert.False(success);
        Assert.Equal("E-Mail-Adresse oder Passwort ist falsch.", sut.LoginError);
        Assert.False(sut.IsBusy);
    }

    [Fact]
    public async Task LoginAsync_Should_SignInAndRedirect_When_Successful()
    {
        // Arrange
        LoginViewModel sut = CreateSut();
        sut.Email = " user@example.com ";
        sut.Password = "Secret123!";

        // Act
        bool success = await sut.LoginAsync();

        // Assert
        Assert.True(success);
        Assert.Null(sut.LoginError);
        Assert.Equal("http://localhost/home", _navManager.Uri);
        Assert.Equal(["""POST /session {"email":"user@example.com","password":"Secret123!"}"""], _website.Requests);
        _toastMock.Verify(t => t.ShowSuccess("Erfolgreich angemeldet. Willkommen zurück!", "Login", 4000), Times.Once);
    }
}

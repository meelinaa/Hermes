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
        _toastMock.Verify(t => t.ShowSuccess("Erfolgreich angemeldet. Willkommen zurück!", "Login"), Times.Once);
    }

    /// <summary>
    /// The password is right, but the user has turned on two-factor sign-in. The page then asks for the code, without an
    /// error, and sends the address, the password, and the code again.
    /// </summary>
    [Fact]
    public async Task LoginAsync_Should_AskForCode_When_TwoFactorSignInIsOn()
    {
        // Arrange
        LoginViewModel sut = CreateSut();
        sut.Email = "erika@example.com";
        sut.Password = "Secret123!";
        _website.Answer("""{"type":"https://hermes.dev/problems/two-factor-required","status":401}""", HttpStatusCode.Unauthorized);

        // Act & Assert
        Assert.False(await sut.LoginAsync());
        Assert.True(sut.IsCodeNeeded);
        Assert.Null(sut.LoginError);

        Assert.False(await sut.LoginAsync());
        Assert.Equal("Bitte gib den Code aus deiner Authenticator-App oder einen Wiederherstellungscode ein.", sut.LoginError);
        Assert.Single(_website.Requests);

        _website.Respond = null;
        sut.Code = " 123 456 ";
        Assert.True(await sut.LoginAsync());
        Assert.Equal("""POST /session {"email":"erika@example.com","password":"Secret123!","twoFactorCode":"123 456"}""", _website.Requests[^1]);
        Assert.Equal("http://localhost/home", _navManager.Uri);
    }

    /// <summary>
    /// A wrong code is cleared, so the next one can be typed right away. Too many wrong codes show how long to wait.
    /// </summary>
    [Theory]
    [InlineData("invalid-two-factor-code", HttpStatusCode.BadRequest, "Der Code stimmt nicht, ist abgelaufen oder wurde schon verwendet. Nimm den aktuellen Code aus deiner App.", "")]
    [InlineData("two-factor-locked", HttpStatusCode.TooManyRequests, "Das waren zu viele falsche Codes. Versuche es in etwa 15 Minuten noch einmal.", "654321")]
    public async Task LoginAsync_Should_ExplainWrongCodes(string type, HttpStatusCode status, string message, string codeAfterwards)
    {
        // Arrange
        LoginViewModel sut = await CreateSutThatNeedsCodeAsync();
        sut.Code = "654321";
        _website.Answer($$"""{"type":"https://hermes.dev/problems/{{type}}"}""", status, TimeSpan.FromMinutes(15));

        // Act
        bool success = await sut.LoginAsync();

        // Assert
        Assert.False(success);
        Assert.Equal((message, codeAfterwards, true), (sut.LoginError, sut.Code, sut.IsCodeNeeded));
    }

    /// <summary>
    /// Going back to the address and the password forgets the password and the code, e.g. to sign in with another account.
    /// </summary>
    [Fact]
    public async Task ChangeCredentials_Should_GoBackToPassword()
    {
        LoginViewModel sut = await CreateSutThatNeedsCodeAsync();
        sut.Code = "123456";

        sut.ChangeCredentials();

        Assert.Equal((false, "", "", "erika@example.com"), (sut.IsCodeNeeded, sut.Code, sut.Password, sut.Email));
    }

    private async Task<LoginViewModel> CreateSutThatNeedsCodeAsync()
    {
        LoginViewModel sut = CreateSut();
        sut.Email = "erika@example.com";
        sut.Password = "Secret123!";
        _website.Answer("""{"type":"https://hermes.dev/problems/two-factor-required"}""", HttpStatusCode.Unauthorized);
        await sut.LoginAsync();
        Assert.True(sut.IsCodeNeeded);
        return sut;
    }
}

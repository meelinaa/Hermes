using Hermes.WebFrontend.Client.ApiModels;
using Hermes.WebFrontend.Client.Services.Api;
using Hermes.WebFrontend.Client.Services.Notifications;
using Hermes.WebFrontend.Client.Tests.Infrastructure;
using Hermes.WebFrontend.Client.ViewModels;
using Microsoft.Extensions.Time.Testing;
using Moq;
using Xunit;

namespace Hermes.WebFrontend.Client.Tests.ViewModels;

/// <summary>
/// Unit tests verifying live validation rules and registration flows in <see cref="RegisterViewModel"/>.
/// </summary>
public sealed class RegisterViewModelTests
{
    private readonly Mock<IAuthApiClient> _authApiMock = new();
    private readonly FakeWebsite _website = new();
    private readonly TestNavigationManager _navManager = new();
    private readonly Mock<IToastNotificationService> _toastMock = new();

    private readonly FakeTimeProvider _time = CreateTimeIn("Europe/Berlin");

    private RegisterViewModel CreateSut() => new(_authApiMock.Object, _website.Session, _navManager, _toastMock.Object, _time);

    private static FakeTimeProvider CreateTimeIn(string timeZone)
    {
        FakeTimeProvider time = new();
        time.SetLocalTimeZone(TimeZoneInfo.FindSystemTimeZoneById(timeZone));
        return time;
    }

    [Theory]
    [InlineData(true, "http://localhost/home")]
    [InlineData(false, "http://localhost/")]
    public async Task InitializeAsync_Should_OnlyRedirectToHome_When_SignedIn(bool isSignedIn, string expectedUri)
    {
        // Arrange
        _website.User = isSignedIn ? FakeWebsite.Erika : null;
        RegisterViewModel sut = CreateSut();

        // Act
        await sut.InitializeAsync();

        // Assert
        Assert.Equal(expectedUri, _navManager.Uri);
    }

    /// <summary>
    /// Tests that the app notices typos right away, so nobody waits for a mail that will never be sent (M32).
    /// </summary>
    [Theory]
    [InlineData(" valid@domain.com ", true)]
    [InlineData("info@müller.de", true)]
    [InlineData("not-an-email", false)]
    [InlineData("max muster@domain.com", false)]
    [InlineData("max@domain,com", false)]
    [InlineData("max@domain.com (text)", false)]
    [InlineData("", false)]
    public void EmailFormat_Should_ValidateFormat(string email, bool expectedValid)
    {
        // Arrange
        RegisterViewModel sut = CreateSut();
        sut.Email = email;

        // Assert
        Assert.Equal(expectedValid, sut.EmailFormatOk);
    }

    /// <summary>
    /// Tests each field on its own, so a missing check is always noticed.
    /// </summary>
    [Theory]
    [InlineData(" ", "valid@domain.com", "StrongPassword123!")]
    [InlineData("user", "invalid-email", "StrongPassword123!")]
    [InlineData("user", "valid@domain.com", "weak")]
    public async Task RegisterAsync_Should_PreventExecution_When_OneFieldIsInvalid(string username, string email, string password)
    {
        // Arrange
        RegisterViewModel sut = CreateSut();
        sut.Username = username;
        sut.Email = email;
        sut.Password = password;

        // Act
        bool success = await sut.RegisterAsync();

        // Assert
        Assert.False(success);
        Assert.False(sut.CanRegister);
        Assert.False(sut.IsBusy);
        _authApiMock.Verify(a => a.RegisterAsync(It.IsAny<RegisterRequestDto>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task RegisterAsync_Should_SetError_When_RegistrationApiFails()
    {
        // Arrange
        RegisterViewModel sut = CreateSut();
        sut.Username = "user";
        sut.Email = "taken@domain.com";
        sut.Password = "StrongPassword123!";

        _authApiMock.Setup(a => a.RegisterAsync(It.IsAny<RegisterRequestDto>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(ApiResult<UserScopeDto>.Failure("Diese E-Mail ist bereits registriert."));

        // Act
        bool success = await sut.RegisterAsync();

        // Assert
        Assert.False(success);
        Assert.Equal("Diese E-Mail ist bereits registriert.", sut.RegisterError);
        Assert.Empty(_website.Requests);
    }

    /// <summary>
    /// Tests that the user learns that the account exists if only signing in fails (F16). They used to see only the reason,
    /// so they registered again, and the API rejected their email address.
    /// </summary>
    [Fact]
    public async Task RegisterAsync_Should_SayThatAccountExists_When_SigningInFails()
    {
        // Arrange
        RegisterViewModel sut = CreateSut();
        sut.Username = "newuser";
        sut.Email = "new@domain.com";
        sut.Password = "StrongPassword123!";
        _authApiMock.Setup(a => a.RegisterAsync(It.IsAny<RegisterRequestDto>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(ApiResult<UserScopeDto>.Success(new UserScopeDto()));
        _website.Fail("offline");

        // Act
        bool success = await sut.RegisterAsync();

        // Assert
        Assert.False(success);
        Assert.Equal("Dein Konto ist angelegt, aber die Anmeldung hat nicht geklappt. Bitte melde dich auf der Anmeldeseite an.", sut.RegisterError);
    }

    [Fact]
    public async Task RegisterAsync_Should_AutoLoginAndRedirect_When_RegistrationSucceeds()
    {
        // Arrange
        RegisterViewModel sut = CreateSut();
        sut.Username = "newuser";
        sut.Email = " new@domain.com ";
        sut.Password = "StrongPassword123!";

        UserScopeDto userScope = new() { UserId = 10, Email = "new@domain.com", Name = "newuser", IsEmailVerified = true };

        _authApiMock.Setup(a => a.RegisterAsync(It.IsAny<RegisterRequestDto>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(ApiResult<UserScopeDto>.Success(userScope));

        // Act
        bool success = await sut.RegisterAsync();

        // Assert
        Assert.True(success);
        Assert.Null(sut.RegisterError);
        _authApiMock.Verify(a => a.RegisterAsync(
            It.Is<RegisterRequestDto>(request => request.Email == "new@domain.com" && request.TimeZone == "Europe/Berlin"),
            It.IsAny<CancellationToken>()));
        Assert.Equal(("/home", true), (_navManager.LastNavigatedUri, _navManager.LastReplace));
        Assert.Equal(["""POST /session {"email":"new@domain.com","password":"StrongPassword123!"}"""], _website.Requests);
        _toastMock.Verify(t => t.ShowSuccess("Konto erfolgreich erstellt! Willkommen bei Hermes.", "Registrierung"), Times.Once);
    }
}

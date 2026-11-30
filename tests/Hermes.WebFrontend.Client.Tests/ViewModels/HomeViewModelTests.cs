using Hermes.WebFrontend.Client.ApiModels;
using Hermes.WebFrontend.Client.Model;
using Hermes.WebFrontend.Client.Services.Api;
using Hermes.WebFrontend.Client.Services.User;
using Hermes.WebFrontend.Client.Tests.Infrastructure;
using Hermes.WebFrontend.Client.ViewModels;
using Moq;
using Xunit;

namespace Hermes.WebFrontend.Client.Tests.ViewModels;

/// <summary>
/// Unit tests verifying personalized greeting composition and profile refresh subscriptions in <see cref="HomeViewModel"/>.
/// </summary>
public sealed class HomeViewModelTests
{
    private static readonly SessionUserDto _user = new(42, "someuser");

    private readonly Mock<IUserApiClient> _userApiMock = new();
    private readonly UserProfileRefreshStore _profileRefresh = new();

    private HomeViewModel CreateSut(SessionUserDto? user) =>
        new(_userApiMock.Object, new FakeWebsite(user).Session, _profileRefresh);

    [Fact]
    public async Task InitializeAsync_Should_PopulateWelcomeLine_From_UserProfileApi_When_Available()
    {
        // Arrange
        HomeViewModel sut = CreateSut(_user);
        UserScopeDto userScope = new() { UserId = 42, Name = "Max Mustermann", Email = "max@test.de" };
        _userApiMock.Setup(u => u.GetUserProfileAsync(42, It.IsAny<CancellationToken>()))
            .ReturnsAsync(ApiResult<UserScopeDto>.Success(userScope));

        // Act
        await sut.InitializeAsync();

        // Assert
        Assert.Equal("Willkommen Max Mustermann.", sut.WelcomeLine);
    }

    [Theory]
    [InlineData("someuser", "Willkommen someuser.")]
    [InlineData(" ", "Willkommen.")]
    [InlineData(null, "Willkommen.")]
    public async Task InitializeAsync_Should_FallbackToSessionName_When_ApiFails(string? name, string expectedLine)
    {
        // Arrange
        HomeViewModel sut = CreateSut(new SessionUserDto(42, name));
        _userApiMock.Setup(u => u.GetUserProfileAsync(42, It.IsAny<CancellationToken>()))
            .ReturnsAsync(ApiResult<UserScopeDto>.Failure("Network error"));

        // Act
        await sut.InitializeAsync();

        // Assert
        Assert.Equal(expectedLine, sut.WelcomeLine);
    }

    [Fact]
    public async Task WelcomeLine_Should_HaveNoName_When_LoadingOrNobodyIsSignedIn()
    {
        // Arrange
        HomeViewModel sut = CreateSut(null);
        Assert.Equal("Willkommen.", sut.WelcomeLine);

        // Act
        await sut.InitializeAsync();

        // Assert
        Assert.Equal("Willkommen.", sut.WelcomeLine);
    }

    [Fact]
    public async Task ProfileRefresh_Should_ReloadWelcomeGreeting()
    {
        // Arrange
        HomeViewModel sut = CreateSut(_user);
        UserScopeDto initialScope = new() { UserId = 42, Name = "Old Name" };
        UserScopeDto updatedScope = new() { UserId = 42, Name = "New Name" };

        _userApiMock.SetupSequence(u => u.GetUserProfileAsync(42, It.IsAny<CancellationToken>()))
            .ReturnsAsync(ApiResult<UserScopeDto>.Success(initialScope))
            .ReturnsAsync(ApiResult<UserScopeDto>.Success(updatedScope));

        await sut.InitializeAsync();
        Assert.Equal("Willkommen Old Name.", sut.WelcomeLine);
        string? shownLine = null;
        sut.StateChanged += () => shownLine = sut.WelcomeLine;

        // Act
        await _profileRefresh.NotifyAsync();

        // Assert
        Assert.Equal("Willkommen New Name.", shownLine);
    }
}

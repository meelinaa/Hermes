using Hermes.WebFrontend.Client.ApiModels;
using Hermes.WebFrontend.Client.Model;
using Hermes.WebFrontend.Client.Services.Api;
using Hermes.WebFrontend.Client.Services.User;
using Hermes.WebFrontend.Client.Tests.Infrastructure;
using Hermes.WebFrontend.Client.ViewModels;
using Microsoft.Extensions.Time.Testing;
using Moq;
using Xunit;

namespace Hermes.WebFrontend.Client.Tests.ViewModels;

/// <summary>
/// Unit tests verifying personalized greeting composition and profile refresh subscriptions in <see cref="HomeViewModel"/>.
/// </summary>
public sealed class HomeViewModelTests
{
    private static readonly SessionUserDto _user = new(42, "someuser");

    private const string TWO_NEWSLETTERS =
        """
        { "items": [
            { "id": 7, "keywords": ["KI"], "sendOnWeekdays": ["Monday"], "sendAtTimes": ["09:00:00"], "isEnabled": true,
              "nextDeliveryUtc": "2026-12-07T08:00:00Z" },
            { "id": 9, "sendOnWeekdays": ["Friday"], "sendAtTimes": ["18:30:00"], "isEnabled": false, "nextDeliveryUtc": null }
          ], "page": 1, "pageSize": 20, "totalCount": 2, "totalPages": 1, "hasNextPage": false }
        """;

    private readonly Mock<IUserApiClient> _userApiMock = new();
    private readonly UserProfileRefreshStore _profileRefresh = new();
    private readonly FakeWebsite _api = new();

    /// <summary>Thursday, 3 December 2026, 10:00 in Berlin</summary>
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 3, 9, 0, 0, TimeSpan.Zero));

    public HomeViewModelTests()
    {
        _time.SetLocalTimeZone(TimeZoneInfo.FindSystemTimeZoneById("Europe/Berlin"));
        _api.Answer(TWO_NEWSLETTERS);
        _userApiMock.Setup(u => u.GetUserProfileAsync(42, It.IsAny<CancellationToken>()))
            .ReturnsAsync(ApiResult<UserScopeDto>.Failure("Network error"));
    }

    private HomeViewModel CreateSut(SessionUserDto? user) =>
        new(_userApiMock.Object, new NewsSubscriptionApiClient(_api.Api), new FakeWebsite(user).Session, _profileRefresh, _time);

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

    /// <summary>
    /// The home page shows a poster for each newsletter, in the order in which they were created.
    /// </summary>
    [Fact]
    public async Task InitializeAsync_Should_CreatePosterForEachNewsletter()
    {
        // Arrange
        HomeViewModel sut = CreateSut(_user);
        Assert.True(sut.PostersLoading);

        // Act
        await sut.InitializeAsync();

        // Assert
        Assert.Equal(["GET /api/v1/users/42/newsletter-subscriptions?page=1&pageSize=20&sort=id"], _api.Requests);
        Assert.Equal(
            [("01", "KI", "09:00", "Mo 7.12."), ("02", "Ohne Schlagworte", null, "pausiert")],
            sut.Posters.Select(poster => (poster.Number, poster.Title, poster.NextTime, poster.NextDay)));
        Assert.False(sut.PostersLoading);
        Assert.Null(sut.PostersError);
        Assert.False(sut.HasMoreNewsletters);
    }

    [Fact]
    public async Task LoadNewslettersAsync_Should_LinkToList_When_ThereAreMoreNewsletters()
    {
        // Arrange
        _api.Answer(TWO_NEWSLETTERS.Replace("\"hasNextPage\": false", "\"hasNextPage\": true", StringComparison.Ordinal));
        HomeViewModel sut = CreateSut(_user);

        // Act
        await sut.LoadNewslettersAsync();

        // Assert
        Assert.True(sut.HasMoreNewsletters);
    }

    /// <summary>
    /// If the newsletters cannot be loaded, the page says why and the user can try again.
    /// </summary>
    [Fact]
    public async Task LoadNewslettersAsync_Should_ReportError_AndWorkAgainLater()
    {
        // Arrange
        HomeViewModel sut = CreateSut(_user);
        _api.Fail("offline");
        List<bool> loading = [];
        sut.StateChanged += () => loading.Add(sut.PostersLoading);

        // Act & Assert
        await sut.LoadNewslettersAsync();
        Assert.Equal(ConnectionProblem.MESSAGE, sut.PostersError);
        Assert.Empty(sut.Posters);
        Assert.False(sut.PostersLoading);

        _api.Answer(TWO_NEWSLETTERS);
        await sut.LoadNewslettersAsync();
        Assert.Null(sut.PostersError);
        Assert.Equal(2, sut.Posters.Count);
        Assert.Equal([true, false, true, false], loading);
    }

    [Fact]
    public async Task LoadNewslettersAsync_Should_AskToSignIn_When_NobodyIsSignedIn()
    {
        // Arrange
        HomeViewModel sut = CreateSut(null);

        // Act
        await sut.LoadNewslettersAsync();

        // Assert
        Assert.Equal("Bitte erneut anmelden.", sut.PostersError);
        Assert.Empty(_api.Requests);
    }
}

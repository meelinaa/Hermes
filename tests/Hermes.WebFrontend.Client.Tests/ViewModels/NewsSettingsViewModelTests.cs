using System.Net;
using Blazored.LocalStorage;
using Hermes.WebFrontend.Client.ApiModels;
using Hermes.WebFrontend.Client.ApiModels.Enums;
using Hermes.WebFrontend.Client.Enums;
using Hermes.WebFrontend.Client.Services.Auth;
using Hermes.WebFrontend.Client.Services.NewsService;
using Hermes.WebFrontend.Client.Services.Notifications;
using Hermes.WebFrontend.Client.ViewModels;
using Microsoft.Extensions.Logging;
using Moq;
using Moq.Protected;
using Xunit;

namespace Hermes.WebFrontend.Client.Tests.ViewModels;

/// <summary>
/// Unit tests verifying subscription filtering, list navigation, and state operations in <see cref="NewsSettingsViewModel"/>.
/// </summary>
public sealed class NewsSettingsViewModelTests
{
    private const string ValidTestJwtToken = "eyJhbGciOiJIUzI1NiIsInR5cCI6IkpXVCJ9.eyJzdWIiOiI0MiIsIm5hbWUiOiJ0ZXN0ZXIifQ.dummy";

    private readonly Mock<ILocalStorageService> _localStorageMock = new();
    private readonly NewsSubscriptionApiClient _newsClient = new(new Mock<ILogger<NewsSubscriptionApiClient>>().Object);
    private readonly Mock<IToastNotificationService> _toastMock = new();

    private NewsSettingsViewModel CreateSut(HttpMessageHandler? handler = null)
    {
        _localStorageMock.Setup(s => s.GetItemAsync<string>("hermes.auth.accessToken", It.IsAny<CancellationToken>()))
            .ReturnsAsync(ValidTestJwtToken);
        AuthTokenStore store = new(_localStorageMock.Object);
        HttpClient client = handler != null ? new HttpClient(handler) : new HttpClient();
        client.BaseAddress = new Uri("http://localhost/");
        return new NewsSettingsViewModel(_newsClient, client, store, _toastMock.Object);
    }

    [Fact]
    public void FormattingHelpers_Should_FormatKeywordsCategoriesAndWeekdays()
    {
        // Arrange
        NewsSubscriptionDto dto = new()
        {
            Id = 1,
            Keywords = ["AI", "Tech"],
            Category = [NewsCategory.Technology, NewsCategory.Business],
            Languages = [Language.German],
            Countries = [Country.Germany],
            SendOnWeekdays = [Weekdays.Monday, Weekdays.Friday],
            SendAtTimes = [new TimeOnly(8, 30)],
            IsEnabled = true
        };

        // Assert
        Assert.Equal("AI, Tech", NewsSettingsViewModel.TitleFor(dto));
        Assert.Equal("AI, Tech", NewsSettingsViewModel.FormatKeywords(dto));
        Assert.Contains("Technologie", NewsSettingsViewModel.FormatCategories(dto));
        Assert.Contains("Deutsch", NewsSettingsViewModel.FormatLanguages(dto));
        Assert.Contains("Deutschland", NewsSettingsViewModel.FormatCountries(dto));
        Assert.Equal("Mo, Fr", NewsSettingsViewModel.FormatWeekdays(dto));
        Assert.Equal("08:30", NewsSettingsViewModel.FormatTimes(dto));
    }

    [Fact]
    public void ToggleFilters_Should_InvertShowFilters()
    {
        // Arrange
        NewsSettingsViewModel sut = CreateSut();
        Assert.False(sut.ShowFilters);

        // Act
        sut.ToggleFilters();

        // Assert
        Assert.True(sut.ShowFilters);
    }

    [Fact]
    public void StartCreate_And_StartEdit_Should_ConfigureEditorState()
    {
        // Arrange
        NewsSettingsViewModel sut = CreateSut();
        NewsSubscriptionDto dto = new() { Id = 42 };

        // Act 1: Create
        sut.StartCreate();
        Assert.True(sut.ShowForm);
        Assert.Null(sut.EditModel);

        // Act 2: Edit
        sut.StartEdit(dto);
        Assert.True(sut.ShowForm);
        Assert.Equal(42, sut.EditModel?.Id);
    }

    [Fact]
    public async Task DeleteAsync_Should_ShowSuccessToast_When_Successful()
    {
        // Arrange
        Mock<HttpMessageHandler> handlerMock = new();
        HttpResponseMessage httpResponse = new(HttpStatusCode.NoContent);

        handlerMock.Protected()
            .Setup<Task<HttpResponseMessage>>(
                "SendAsync",
                ItExpr.IsAny<HttpRequestMessage>(),
                ItExpr.IsAny<CancellationToken>())
            .ReturnsAsync(httpResponse);

        NewsSettingsViewModel sut = CreateSut(handlerMock.Object);
        NewsSubscriptionDto dto = new() { Id = 77 };

        // Act
        await sut.DeleteAsync(dto);

        // Assert
        _toastMock.Verify(t => t.ShowSuccess("Abonnement #77 erfolgreich gelöscht.", "News-Abonnements", 4000), Times.Once);
    }

    [Fact]
    public async Task ToggleEnabledAsync_Should_ShowInfoToast_When_Successful()
    {
        // Arrange
        Mock<HttpMessageHandler> handlerMock = new();
        HttpResponseMessage httpResponse = new(HttpStatusCode.NoContent);

        handlerMock.Protected()
            .Setup<Task<HttpResponseMessage>>(
                "SendAsync",
                ItExpr.IsAny<HttpRequestMessage>(),
                ItExpr.IsAny<CancellationToken>())
            .ReturnsAsync(httpResponse);

        NewsSettingsViewModel sut = CreateSut(handlerMock.Object);
        NewsSubscriptionDto dto = new() { Id = 88, IsEnabled = false };

        // Act
        await sut.ToggleEnabledAsync(dto, targetEnabled: true);

        // Assert
        _toastMock.Verify(t => t.ShowInfo("Abonnement #88 aktiviert.", "News-Abonnements", 4000), Times.Once);
    }

    /// <summary>
    /// Tests that an unverified user sees why activating failed, while the list stays visible and is reloaded,
    /// so the switch shows the saved state again. Previously the error replaced the whole list.
    /// </summary>
    [Fact]
    public async Task ToggleEnabledAsync_Should_ShowErrorToastAndKeepList_When_EmailIsNotVerified()
    {
        // Arrange
        Mock<HttpMessageHandler> handlerMock = new();
        handlerMock.Protected()
            .Setup<Task<HttpResponseMessage>>(
                "SendAsync",
                ItExpr.Is<HttpRequestMessage>(request => request.Method == HttpMethod.Put),
                ItExpr.IsAny<CancellationToken>())
            .ReturnsAsync(() => new HttpResponseMessage(HttpStatusCode.Forbidden)
            {
                Content = new StringContent($$"""{ "type": "{{HermesApiProblemTypeConstants.EMAIL_NOT_VERIFIED}}", "detail": "English detail" }"""),
            });
        handlerMock.Protected()
            .Setup<Task<HttpResponseMessage>>(
                "SendAsync",
                ItExpr.Is<HttpRequestMessage>(request => request.Method == HttpMethod.Get),
                ItExpr.IsAny<CancellationToken>())
            .ReturnsAsync(() => new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("""{ "items": [ { "id": 88, "isEnabled": false } ], "page": 1, "pageSize": 20 }"""),
            });

        NewsSettingsViewModel sut = CreateSut(handlerMock.Object);

        // Act
        await sut.ToggleEnabledAsync(new NewsSubscriptionDto { Id = 88, IsEnabled = false }, targetEnabled: true);

        // Assert
        _toastMock.Verify(
            t => t.ShowError(It.Is<string>(message => message.Contains("verifiziere zuerst deine E-Mail-Adresse")), "News-Abonnements", 5000),
            Times.Once);
        Assert.Null(sut.LoadError);
        Assert.False(Assert.Single(sut.Items).IsEnabled);
        Assert.Null(sut.TogglingId);
    }
}

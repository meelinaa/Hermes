using System.Net;
using Hermes.WebFrontend.Client.ApiModels;
using Hermes.WebFrontend.Client.ApiModels.Enums;
using Hermes.WebFrontend.Client.Enums;
using Hermes.WebFrontend.Client.Services.NewsService;
using Hermes.WebFrontend.Client.Services.Notifications;
using Hermes.WebFrontend.Client.Tests.Infrastructure;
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
    private readonly NewsSubscriptionApiClient _newsClient = new(new Mock<ILogger<NewsSubscriptionApiClient>>().Object);
    private readonly Mock<IToastNotificationService> _toastMock = new();

    private NewsSettingsViewModel CreateSut(HttpMessageHandler? handler = null)
    {
        HttpClient client = handler != null ? new HttpClient(handler) : new HttpClient();
        client.BaseAddress = new Uri("http://localhost/");
        return new NewsSettingsViewModel(_newsClient, client, new FakeWebsite(FakeWebsite.Erika).Session, _toastMock.Object);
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

    /// <summary>
    /// Tests that newsletters are only deleted after the user has confirmed this (F12).
    /// </summary>
    [Fact]
    public async Task DeleteAsync_Should_OnlyDelete_When_Confirmed()
    {
        // Arrange
        FakeWebsite api = new();
        NewsSettingsViewModel sut = CreateSut(api);
        NewsSubscriptionDto newsletter = new() { Id = 77, Keywords = ["Klima", "Energie"] };

        // Act & Assert: not confirmed
        sut.AskBeforeDeleting(newsletter);
        Assert.Same(newsletter, sut.NewsletterToDelete);
        sut.CancelDeleting();
        await sut.DeleteAsync();
        Assert.Empty(api.Requests);

        // Act & Assert: confirmed
        sut.AskBeforeDeleting(newsletter);
        await sut.DeleteAsync();
        Assert.Equal("DELETE /api/v1/users/42/newsletter-subscriptions/77", api.Requests[0]);
        Assert.Null(sut.NewsletterToDelete);
        _toastMock.Verify(t => t.ShowSuccess("„Klima, Energie“ wurde gelöscht.", "Newsletter", 4000), Times.Once);
    }

    /// <summary>
    /// Tests that the user learns why the newsletter was not deleted and can try again. The list stays visible.
    /// </summary>
    [Theory]
    [InlineData("offline", "Hermes ist gerade nicht erreichbar. Bitte versuche es in ein paar Minuten noch einmal.")]
    [InlineData("500", "Anfrage fehlgeschlagen (500).")]
    public async Task DeleteAsync_Should_ShowError_When_Failing(string problem, string expectedError)
    {
        // Arrange
        FakeWebsite api = new();
        NewsSettingsViewModel sut = CreateSut(api);
        sut.AskBeforeDeleting(new NewsSubscriptionDto { Id = 77 });
        api.Fail(problem);

        // Act
        await sut.DeleteAsync();

        // Assert
        Assert.Equal((expectedError, null, null), (sut.DeleteError, sut.LoadError, sut.DeletingId));
        Assert.NotNull(sut.NewsletterToDelete);

        // The error disappears when another newsletter should be deleted.
        sut.AskBeforeDeleting(new NewsSubscriptionDto { Id = 78 });
        Assert.Null(sut.DeleteError);
    }

    /// <summary>
    /// Tests that the dialog stays open while the newsletter is being deleted, and that it is only deleted once.
    /// </summary>
    [Fact]
    public async Task DeleteAsync_Should_IgnoreOtherActions_While_Running()
    {
        // Arrange
        FakeWebsite api = new();
        NewsSettingsViewModel sut = CreateSut(api);
        sut.AskBeforeDeleting(new NewsSubscriptionDto { Id = 77 });
        TaskCompletionSource<HttpResponseMessage> response = new();
        api.Respond = () => response.Task;

        // Act
        Task delete = sut.DeleteAsync();
        Task deleteAgain = sut.DeleteAsync();
        sut.CancelDeleting();

        // Assert
        Assert.Equal(77, sut.NewsletterToDelete?.Id);
        Assert.Single(api.Requests);
        response.SetResult(new HttpResponseMessage(HttpStatusCode.InternalServerError));
        await Task.WhenAll(delete, deleteAgain);
    }

    /// <summary>
    /// Tests that the app only sends the new state (M7), so an outdated list cannot overwrite changes from another tab.
    /// </summary>
    [Theory]
    [InlineData(true, "Abonnement #88 aktiviert.")]
    [InlineData(false, "Abonnement #88 deaktiviert.")]
    public async Task ToggleEnabledAsync_Should_OnlySendState(bool targetEnabled, string expectedToast)
    {
        // Arrange
        List<string> requests = [];
        Mock<HttpMessageHandler> handlerMock = new();
        handlerMock.Protected()
            .Setup<Task<HttpResponseMessage>>(
                "SendAsync",
                ItExpr.IsAny<HttpRequestMessage>(),
                ItExpr.IsAny<CancellationToken>())
            .Returns<HttpRequestMessage, CancellationToken>(async (request, cancellationToken) =>
            {
                string body = request.Content is null ? "" : await request.Content.ReadAsStringAsync(cancellationToken);
                requests.Add($"{request.Method} {request.RequestUri!.AbsolutePath} {body}");
                return new HttpResponseMessage(HttpStatusCode.NoContent);
            });

        NewsSettingsViewModel sut = CreateSut(handlerMock.Object);
        NewsSubscriptionDto dto = new() { Id = 88, IsEnabled = !targetEnabled, Keywords = ["outdated"] };

        // Act
        await sut.ToggleEnabledAsync(dto, targetEnabled);

        // Assert
        Assert.Equal(
            $$"""PATCH /api/v1/users/42/newsletter-subscriptions/88 {"isEnabled":{{(targetEnabled ? "true" : "false")}}}""",
            requests[0]);
        _toastMock.Verify(t => t.ShowInfo(expectedToast, "News-Abonnements", 4000), Times.Once);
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
                ItExpr.Is<HttpRequestMessage>(request => request.Method == HttpMethod.Patch),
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

using System.Net;
using Hermes.WebFrontend.Client.ApiModels;
using Hermes.WebFrontend.Client.ApiModels.Enums;
using Hermes.WebFrontend.Client.Enums;
using Hermes.WebFrontend.Client.Services.Api;
using Hermes.WebFrontend.Client.Services.Notifications;
using Hermes.WebFrontend.Client.Tests.Infrastructure;
using Hermes.WebFrontend.Client.ViewModels;
using Moq;
using Xunit;

namespace Hermes.WebFrontend.Client.Tests.ViewModels;

/// <summary>
/// Unit tests verifying subscription filtering, list navigation, and state operations in <see cref="NewsSettingsViewModel"/>.
/// </summary>
public sealed class NewsSettingsViewModelTests
{
    private readonly Mock<IToastNotificationService> _toastMock = new();

    private NewsSettingsViewModel CreateSut(FakeWebsite? api = null) =>
        new(new NewsSubscriptionApiClient((api ?? new FakeWebsite()).Api), new FakeWebsite(FakeWebsite.Erika).Session, _toastMock.Object);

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

    /// <summary>
    /// Tests that the list shows the answer of the API, and only a message if there is none (F16).
    /// </summary>
    [Fact]
    public async Task LoadListAsync_Should_ShowPageOrError()
    {
        // Arrange
        FakeWebsite api = new();
        NewsSettingsViewModel sut = CreateSut(api);
        api.Answer("""{ "items": [{ "id": 88 }], "page": 3, "totalCount": 41, "totalPages": 5, "hasNextPage": true }""");

        // Act & Assert: page
        await sut.LoadListAsync();
        Assert.Equal(88, Assert.Single(sut.Items).Id);
        Assert.Equal((3, 41, 5, true, null), (sut.CurrentPage, sut.TotalCount, sut.TotalPages, sut.HasNextPage, sut.LoadError));

        // Act & Assert: error. Loading again shows the same page.
        api.Fail("offline");
        await sut.LoadListAsync();
        Assert.Empty(sut.Items);
        Assert.Equal(
            (3, null, null, false, ConnectionProblem.MESSAGE),
            (sut.CurrentPage, sut.TotalCount, sut.TotalPages, sut.HasNextPage, sut.LoadError));
        Assert.False(sut.Loading);
    }

    /// <summary>
    /// Tests that the list fits the filters (F17). An older answer may arrive later, because the filters can be changed
    /// while the list is loading. It used to replace the newer one.
    /// </summary>
    [Fact]
    public async Task LoadListAsync_Should_IgnoreOlderAnswers()
    {
        // Arrange: the user is known, so the requests are sent in this order
        FakeWebsite website = new(FakeWebsite.Erika);
        await website.Session.GetUserAsync();
        FakeWebsite api = new();
        NewsSettingsViewModel sut = new(new NewsSubscriptionApiClient(api.Api), website.Session, _toastMock.Object);
        TaskCompletionSource<HttpResponseMessage> olderAnswer = new();
        TaskCompletionSource<HttpResponseMessage> newerAnswer = new();
        api.Respond = () => api.Requests.Count == 1 ? olderAnswer.Task : newerAnswer.Task;

        // Act
        Task older = sut.SetSortDescendingAsync(true);
        Task newer = sut.SetSortDescendingAsync(false);
        newerAnswer.SetResult(new HttpResponseMessage { Content = new StringContent("""{ "items": [{ "id": 1 }], "page": 1 }""") });
        await newer;
        olderAnswer.SetResult(new HttpResponseMessage { Content = new StringContent("""{ "items": [{ "id": 99 }], "page": 1 }""") });
        await older;

        // Assert
        Assert.Equal((1, false), (Assert.Single(sut.Items).Id, sut.Loading));
    }

    /// <summary>
    /// Tests that the last page opens if the current one is gone, e.g. after deleting its only newsletter (F17). The list
    /// used to say that there were no newsletters. If there really are none, the API returns 0 pages.
    /// </summary>
    [Theory]
    [InlineData(2, 2)]
    [InlineData(0, 1)]
    public async Task LoadListAsync_Should_OpenLastPage_When_PageIsGone(int totalPages, int expectedPage)
    {
        // Arrange
        FakeWebsite api = new();
        NewsSettingsViewModel sut = CreateSut(api);
        sut.CurrentPage = 3;
        api.Respond = () => Task.FromResult(new HttpResponseMessage
        {
            Content = new StringContent(
                $$"""{ "items": [{ "id": {{api.Requests.Count}} }], "page": {{(api.Requests.Count == 1 ? 3 : expectedPage)}}, "totalPages": {{totalPages}} }""")
        });

        // Act
        await sut.LoadListAsync();

        // Assert
        Assert.Equal((expectedPage, 2, false), (sut.CurrentPage, Assert.Single(sut.Items).Id, sut.Loading));
        Assert.Equal(["page=3", $"page={expectedPage}"], api.Requests.Select(request => request.Split('?')[1].Split('&')[0]));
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
    [InlineData("500", "Das hat leider nicht geklappt (Fehler 500). Bitte versuche es später noch einmal.")]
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
        FakeWebsite api = new();
        NewsSettingsViewModel sut = CreateSut(api);
        NewsSubscriptionDto newsletter = new() { Id = 88, IsEnabled = !targetEnabled, Keywords = ["outdated"] };

        // Act
        await sut.ToggleEnabledAsync(newsletter, targetEnabled);

        // Assert
        Assert.Equal(
            [$$"""PATCH /api/v1/users/42/newsletter-subscriptions/88 {"isEnabled":{{(targetEnabled ? "true" : "false")}}}"""],
            api.Requests);
        Assert.Equal((targetEnabled, null), (newsletter.IsEnabled, sut.TogglingId));
        _toastMock.Verify(t => t.ShowInfo(expectedToast, "News-Abonnements", 4000), Times.Once);
    }

    /// <summary>
    /// Tests that the switch shows the new state right away but returns to the previous one if this fails (F16). Otherwise,
    /// users could believe that they get no more mails. They see the reason, and the list stays visible. While offline, an
    /// error used to replace the whole page.
    /// </summary>
    [Theory]
    [InlineData("offline", ConnectionProblem.MESSAGE)]
    [InlineData("404", "Das gibt es nicht mehr. Vielleicht hast du es in einem anderen Tab gelöscht.")]
    [InlineData("unverified", "Bitte verifiziere zuerst deine E-Mail-Adresse (Menü „Benutzer“). Bis dahin kannst du Abos nur mit ausgeschaltetem E-Mail-Versand speichern.")]
    public async Task ToggleEnabledAsync_Should_ResetSwitchAndKeepList_When_Failing(string problem, string expectedError)
    {
        // Arrange
        FakeWebsite api = new();
        NewsSettingsViewModel sut = CreateSut(api);
        api.Answer("""{ "items": [{ "id": 88, "isEnabled": false }] }""");
        await sut.LoadListAsync();
        NewsSubscriptionDto newsletter = Assert.Single(sut.Items);
        if (problem == "unverified")
            api.Answer($$"""{ "type": "{{HermesApiProblemTypeConstants.EMAIL_NOT_VERIFIED}}" }""", HttpStatusCode.Forbidden);
        else
            api.Fail(problem);

        List<bool> states = [];
        sut.StateChanged += () => states.Add(newsletter.IsEnabled);

        // Act
        await sut.ToggleEnabledAsync(newsletter, targetEnabled: true);

        // Assert
        Assert.Equal([true, false], states);
        Assert.Same(newsletter, Assert.Single(sut.Items));
        Assert.Null(sut.LoadError);
        _toastMock.Verify(t => t.ShowError(expectedError, "News-Abonnements", 5000), Times.Once);
        Assert.Null(sut.TogglingId);
    }
}

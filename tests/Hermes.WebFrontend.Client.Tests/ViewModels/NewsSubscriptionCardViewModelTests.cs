using System.Globalization;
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
/// Unit tests verifying subscription form validation, multi-select toggles, and save workflows in <see cref="NewsSubscriptionCardViewModel"/>.
/// </summary>
public sealed class NewsSubscriptionCardViewModelTests
{
    private readonly Mock<IToastNotificationService> _toastMock = new();

    private NewsSubscriptionCardViewModel CreateSut(FakeWebsite? api = null) =>
        new(new NewsSubscriptionApiClient((api ?? new FakeWebsite()).Api), new FakeWebsite(FakeWebsite.Erika).Session, _toastMock.Object);

    /// <summary>
    /// Tests that times have a colon in the list and in the form, whatever the browser's language is (L38). For example,
    /// Danish and Finnish use a dot, but time fields only accept a colon. So times used to be missing in the form.
    /// </summary>
    [Fact]
    public void Times_Should_HaveColon_InAllLanguages()
    {
        // Arrange
        NewsSubscriptionCardViewModel sut = CreateSut();
        NewsSubscriptionDto newsletter = new() { Id = 1, SendAtTimes = [new TimeOnly(18, 30), new TimeOnly(8, 0)] };
        CultureInfo previousCulture = CultureInfo.CurrentCulture;
        CultureInfo.CurrentCulture = new CultureInfo("da-DK");
        try
        {
            // Act
            sut.ApplyInitialModel(newsletter);

            // Assert
            Assert.Equal(["08:00", "18:30"], sut.SharedTimes);
            Assert.Equal("08:00, 18:30", NewsSettingsViewModel.FormatTimes(newsletter));
        }
        finally
        {
            CultureInfo.CurrentCulture = previousCulture;
        }
    }

    [Fact]
    public void ApplyInitialModel_Null_Should_ResetToDefaults()
    {
        // Arrange
        NewsSubscriptionCardViewModel sut = CreateSut();
        sut.KeywordsRaw = "Something";
        sut.ToggleCategory(NewsCategory.Business, true);

        // Act
        sut.ApplyInitialModel(null);

        // Assert
        Assert.Equal(0, sut.EditingId);
        Assert.False(sut.IsEditing);
        Assert.Equal(string.Empty, sut.KeywordsRaw);
        Assert.Empty(sut.SelectedCategories);
        Assert.Single(sut.SharedTimes);
        Assert.Equal("10:00", sut.SharedTimes[0]);
    }

    [Fact]
    public void ApplyInitialModel_ExistingDto_Should_PopulateFields()
    {
        // Arrange
        NewsSubscriptionCardViewModel sut = CreateSut();
        NewsSubscriptionDto dto = new()
        {
            Id = 42,
            Keywords = ["Tech", "Climate"],
            Category = [NewsCategory.Technology],
            Languages = [Language.German],
            Countries = [Country.Germany],
            SendOnWeekdays = [Weekdays.Monday, Weekdays.Friday],
            SendAtTimes = [new TimeOnly(9, 15)],
            IsEnabled = false
        };

        // Act
        sut.ApplyInitialModel(dto);

        // Assert
        Assert.Equal(42, sut.EditingId);
        Assert.True(sut.IsEditing);
        Assert.Equal("Tech, Climate", sut.KeywordsRaw);
        Assert.Contains(NewsCategory.Technology, sut.SelectedCategories);
        Assert.Contains(Language.German, sut.SelectedLanguages);
        Assert.Contains(Country.Germany, sut.SelectedCountries);
        Assert.True(sut.DayActive[Weekdays.Monday]);
        Assert.True(sut.DayActive[Weekdays.Friday]);
        Assert.False(sut.DayActive[Weekdays.Tuesday]);
        Assert.Single(sut.SharedTimes);
        Assert.Equal("09:15", sut.SharedTimes[0]);
        Assert.False(sut.IsEnabled);
    }

    [Fact]
    public void MultiSelectToggles_Should_AddAndRemoveSelections()
    {
        // Arrange
        NewsSubscriptionCardViewModel sut = CreateSut();

        // Act & Assert Category
        sut.ToggleCategory(NewsCategory.Sports, true);
        Assert.Contains(NewsCategory.Sports, sut.SelectedCategories);
        sut.ToggleCategory(NewsCategory.Sports, false);
        Assert.DoesNotContain(NewsCategory.Sports, sut.SelectedCategories);

        // Act & Assert Language
        sut.ToggleLanguage(Language.English, true);
        Assert.Contains(Language.English, sut.SelectedLanguages);
        sut.ToggleLanguage(Language.English, false);
        Assert.DoesNotContain(Language.English, sut.SelectedLanguages);

        // Act & Assert Country
        sut.ToggleCountry(Country.Austria, true);
        Assert.Contains(Country.Austria, sut.SelectedCountries);
        sut.ToggleCountry(Country.Austria, false);
        Assert.DoesNotContain(Country.Austria, sut.SelectedCountries);
    }

    [Fact]
    public void TimeSlotManagement_Should_AddChangeAndRemove()
    {
        // Arrange
        NewsSubscriptionCardViewModel sut = CreateSut();
        Assert.Single(sut.SharedTimes);

        // Act 1: Add
        sut.AddSharedTimeSlot();
        Assert.Equal(2, sut.SharedTimes.Count);

        // Act 2: Edit
        sut.SetSharedTime(1, "14:30");
        Assert.Equal("14:30", sut.SharedTimes[1]);

        // Act 3: Remove
        sut.RemoveSharedTimeSlot(1);
        Assert.Single(sut.SharedTimes);
    }

    /// <summary>
    /// Tests that a cleared time field is empty (F17). The previous time used to stay, although the user could not see it.
    /// </summary>
    [Theory]
    [InlineData("")]
    [InlineData(null)]
    public void SetSharedTime_Should_ClearTime(string? value)
    {
        NewsSubscriptionCardViewModel sut = CreateSut();

        sut.SetSharedTime(0, value);

        Assert.Equal([""], sut.SharedTimes);
    }

    /// <summary>
    /// Tests that the form shows the newsletter as it is saved now, not as it was in the list. Until then, the form is not
    /// shown, because the inputs would be lost.
    /// </summary>
    [Fact]
    public async Task LoadAsync_Should_LoadNewsletter()
    {
        // Arrange
        FakeWebsite api = new();
        TaskCompletionSource<HttpResponseMessage> response = new();
        api.Respond = () => response.Task;
        NewsSubscriptionCardViewModel sut = CreateSut(api);

        // Act & Assert: loading
        Task load = sut.LoadAsync(99);
        Assert.True(sut.IsLoading);

        // Act & Assert: loaded
        response.SetResult(new HttpResponseMessage
        {
            Content = new StringContent(
                """{ "id": 99, "keywords": ["Klima"], "sendOnWeekdays": ["Monday"], "sendAtTimes": ["08:30:00"], "isEnabled": false }""")
        });
        await load;
        Assert.Equal(["GET /api/v1/users/42/newsletter-subscriptions/99"], api.Requests);
        Assert.Equal((99, "Klima", false, "08:30"), (sut.EditingId, sut.KeywordsRaw, sut.IsEnabled, Assert.Single(sut.SharedTimes)));
        Assert.Equal((false, null, false), (sut.IsLoading, sut.LoadError, sut.HasChanges));
    }

    /// <summary>
    /// Tests that a new newsletter starts with an empty form.
    /// </summary>
    [Fact]
    public async Task LoadAsync_Should_ShowEmptyForm_When_ThereIsNoId()
    {
        // Arrange
        FakeWebsite api = new();
        NewsSubscriptionCardViewModel sut = CreateSut(api);
        sut.KeywordsRaw = "Klima";

        // Act
        await sut.LoadAsync(null);

        // Assert
        Assert.Equal(("", false, false), (sut.KeywordsRaw, sut.IsEditing, sut.HasChanges));
        Assert.Empty(api.Requests);
    }

    /// <summary>
    /// Tests that the user sees why a newsletter cannot be loaded, until trying again is successful.
    /// </summary>
    [Fact]
    public async Task LoadAsync_Should_ShowError_UntilLoadingIsSuccessful()
    {
        // Arrange
        FakeWebsite api = new();
        NewsSubscriptionCardViewModel sut = CreateSut(api);
        api.Fail("404");

        // Act & Assert
        await sut.LoadAsync(99);
        Assert.Equal((false, "Das gibt es nicht mehr. Vielleicht hast du es in einem anderen Tab gelöscht."), (sut.IsLoading, sut.LoadError));

        api.Answer("""{ "id": 99 }""");
        await sut.LoadAsync(99);
        Assert.Null(sut.LoadError);
    }

    /// <summary>
    /// Tests that the form knows whether there are unsaved changes (F17), for every input. Undoing a change counts as well,
    /// and the order of the selected items does not matter.
    /// </summary>
    [Fact]
    public void HasChanges_Should_NoticeAllInputs()
    {
        // Arrange
        NewsSubscriptionCardViewModel sut = CreateSut();
        Assert.False(sut.HasChanges);
        sut.ApplyInitialModel(new NewsSubscriptionDto
        {
            Id = 99,
            Keywords = ["Klima"],
            Category = [NewsCategory.Business, NewsCategory.Health],
            SendAtTimes = [new TimeOnly(8, 0)]
        });
        Assert.False(sut.HasChanges);

        // Act & Assert
        AssertChange(() => sut.KeywordsRaw = "Wetter", () => sut.KeywordsRaw = " Klima ");
        AssertChange(() => sut.ToggleCategory(NewsCategory.Sports, true), () => sut.ToggleCategory(NewsCategory.Sports, false));
        AssertChange(() => sut.ToggleLanguage(Language.German, true), () => sut.ToggleLanguage(Language.German, false));
        AssertChange(() => sut.ToggleCountry(Country.Austria, true), () => sut.ToggleCountry(Country.Austria, false));
        AssertChange(() => sut.ToggleDay(Weekdays.Monday), () => sut.ToggleDay(Weekdays.Monday));
        AssertChange(() => sut.SetSharedTime(0, "09:00"), () => sut.SetSharedTime(0, "08:00"));
        AssertChange(sut.AddSharedTimeSlot, () => sut.RemoveSharedTimeSlot(1));
        AssertChange(() => sut.IsEnabled = !sut.IsEnabled, () => sut.IsEnabled = !sut.IsEnabled);

        // Act & Assert: the set now contains both in the opposite order
        AssertChange(
            () => sut.ToggleCategory(NewsCategory.Business, false),
            () =>
            {
                sut.ToggleCategory(NewsCategory.Health, false);
                sut.ToggleCategory(NewsCategory.Business, true);
                sut.ToggleCategory(NewsCategory.Health, true);
            });
        Assert.Equal([NewsCategory.Health, NewsCategory.Business], sut.SelectedCategories);

        void AssertChange(Action change, Action undo)
        {
            change();
            Assert.True(sut.HasChanges);
            undo();
            Assert.False(sut.HasChanges);
        }
    }

    [Fact]
    public async Task SaveAsync_Should_ShowError_When_InputsAreNotValid()
    {
        // Arrange: no weekday is selected by default
        FakeWebsite api = new();
        NewsSubscriptionCardViewModel sut = CreateSut(api);

        // Act
        bool success = await sut.SaveAsync();

        // Assert
        Assert.Equal((false, "Wähle mindestens einen Sende-Tag aus.", false), (success, sut.SaveError, sut.IsSaving));
        Assert.Empty(api.Requests);
    }

    /// <summary>
    /// Tests that a new newsletter is created, and that its inputs no longer count as unsaved.
    /// </summary>
    [Fact]
    public async Task SaveAsync_Should_CreateNewsletter_When_ItIsNew()
    {
        // Arrange
        FakeWebsite api = new();
        api.Answer("""{ "userId": 42, "subscriptionId": 99 }""");
        NewsSubscriptionCardViewModel sut = CreateSut(api);
        sut.ApplyInitialModel(null);
        sut.KeywordsRaw = "dotnet, csharp";
        sut.ToggleDay(Weekdays.Monday);
        sut.SetSharedTime(0, "08:00");
        Assert.True(sut.HasChanges);

        // Act
        bool success = await sut.SaveAsync();

        // Assert
        Assert.Equal((true, null, false, false), (success, sut.SaveError, sut.IsSaving, sut.HasChanges));
        Assert.StartsWith("""POST /api/v1/users/42/newsletter-subscriptions {"keywords":["dotnet","csharp"],""", Assert.Single(api.Requests));
        _toastMock.Verify(t => t.ShowSuccess("„dotnet, csharp“ wurde gespeichert.", "Newsletter"), Times.Once);
    }

    /// <summary>
    /// Tests that the newsletter is only saved once, e.g. after clicking twice. The test also ends if this does not work.
    /// </summary>
    [Fact]
    public async Task SaveAsync_Should_IgnoreSecondCall_While_Running()
    {
        // Arrange
        FakeWebsite api = new();
        NewsSubscriptionCardViewModel sut = CreateSut(api);
        sut.ToggleDay(Weekdays.Monday);
        TaskCompletionSource<HttpResponseMessage> response = new();
        api.Respond = () => response.Task;

        // Act
        Task<bool> save = sut.SaveAsync();
        Task<bool> saveAgain = sut.SaveAsync();
        response.SetResult(new HttpResponseMessage(HttpStatusCode.BadGateway));
        await Task.WhenAll(save, saveAgain);

        // Assert
        Assert.Single(api.Requests);
    }

    /// <summary>
    /// Tests that changes are saved in the existing newsletter.
    /// <summary>
    /// Tests that changes are saved in the existing newsletter.
    /// </summary>
    [Fact]
    public async Task SaveAsync_Should_UpdateNewsletter_When_Editing()
    {
        // Arrange
        FakeWebsite api = new();
        NewsSubscriptionCardViewModel sut = CreateSut(api);
        sut.ApplyInitialModel(new NewsSubscriptionDto { Id = 99, SendOnWeekdays = [Weekdays.Monday], SendAtTimes = [new TimeOnly(8, 0)] });
        sut.KeywordsRaw = "dotnet";

        // Act
        bool success = await sut.SaveAsync();

        // Assert
        Assert.Equal((true, null), (success, sut.SaveError));
        Assert.StartsWith("""PUT /api/v1/users/42/newsletter-subscriptions/99 {"id":99,"keywords":["dotnet"],""", Assert.Single(api.Requests));
    }

    /// <summary>
    /// Tests that the user learns why saving failed and can try again. The form used to show raw texts (F16).
    /// </summary>
    [Theory]
    [InlineData(false, "offline", ConnectionProblem.MESSAGE)]
    [InlineData(true, "offline", ConnectionProblem.MESSAGE)]
    [InlineData(true, "404", "Das gibt es nicht mehr. Vielleicht hast du es in einem anderen Tab gelöscht.")]
    public async Task SaveAsync_Should_ShowError_When_Failing(bool isEditing, string problem, string expectedError)
    {
        // Arrange
        FakeWebsite api = new();
        NewsSubscriptionCardViewModel sut = CreateSut(api);
        sut.ApplyInitialModel(isEditing ? new NewsSubscriptionDto { Id = 99 } : null);
        sut.ToggleDay(Weekdays.Monday);
        api.Fail(problem);

        // Act
        bool success = await sut.SaveAsync();

        // Assert
        Assert.Equal((false, expectedError, false, true), (success, sut.SaveError, sut.IsSaving, sut.HasChanges));
        _toastMock.VerifyNoOtherCalls();
    }
}

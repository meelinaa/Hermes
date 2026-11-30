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
    public void TimeSlotManagement_Should_AddRemoveAndNormalize()
    {
        // Arrange
        NewsSubscriptionCardViewModel sut = CreateSut();
        Assert.Single(sut.SharedTimes);

        // Act 1: Add
        sut.AddSharedTimeSlot();
        Assert.Equal(2, sut.SharedTimes.Count);

        // Act 2: Edit
        sut.SetSharedTime(1, "14:30:00");
        Assert.Equal("14:30", sut.SharedTimes[1]);

        // Act 3: Remove
        sut.RemoveSharedTimeSlot(1);
        Assert.Single(sut.SharedTimes);
    }

    [Fact]
    public async Task SaveNewsConfigurationAsync_Should_FailValidation_When_NoWeekdaysSelected()
    {
        // Arrange
        NewsSubscriptionCardViewModel sut = CreateSut();
        // by default all weekdays are false

        // Act
        var (success, _) = await sut.SaveNewsConfigurationAsync();

        // Assert
        Assert.False(success);
        Assert.Equal("Bitte mindestens einen Sendetag wählen.", sut.NewsFeedback);
    }

    [Fact]
    public async Task SaveNewsConfigurationAsync_Should_Succeed_When_ValidNewSubscription()
    {
        // Arrange
        FakeWebsite api = new();
        api.Answer("""{ "userId": 42, "subscriptionId": 99 }""");
        NewsSubscriptionCardViewModel sut = CreateSut(api);
        sut.KeywordsRaw = "dotnet, csharp";
        sut.ToggleDay(Weekdays.Monday);
        sut.SetSharedTime(0, "08:00");

        // Act
        var (success, createdId) = await sut.SaveNewsConfigurationAsync();

        // Assert
        Assert.True(success);
        Assert.Equal(99, createdId);
        Assert.Contains("Newsletter-Abonnement #99", sut.NewsFeedback);
        Assert.StartsWith("""POST /api/v1/users/42/newsletter-subscriptions {"keywords":["dotnet","csharp"],""", Assert.Single(api.Requests));
    }

    /// <summary>
    /// Tests that changes are saved in the existing newsletter.
    /// </summary>
    [Fact]
    public async Task SaveNewsConfigurationAsync_Should_UpdateNewsletter_When_Editing()
    {
        // Arrange
        FakeWebsite api = new();
        NewsSubscriptionCardViewModel sut = CreateSut(api);
        sut.ApplyInitialModel(new NewsSubscriptionDto { Id = 99, SendOnWeekdays = [Weekdays.Monday], SendAtTimes = [new TimeOnly(8, 0)] });
        sut.KeywordsRaw = "dotnet";

        // Act
        (bool success, int? id) = await sut.SaveNewsConfigurationAsync();

        // Assert
        Assert.Equal((true, 99, "Änderungen gespeichert."), (success, id, sut.NewsFeedback));
        Assert.StartsWith("""PUT /api/v1/users/42/newsletter-subscriptions/99 {"id":99,"keywords":["dotnet"],""", Assert.Single(api.Requests));
    }

    /// <summary>
    /// Tests that the user learns why saving failed and can try again. The form used to show raw texts (F16).
    /// </summary>
    [Theory]
    [InlineData(false, "offline", ConnectionProblem.MESSAGE)]
    [InlineData(true, "offline", ConnectionProblem.MESSAGE)]
    [InlineData(true, "404", "Das gibt es nicht mehr. Vielleicht hast du es in einem anderen Tab gelöscht.")]
    public async Task SaveNewsConfigurationAsync_Should_ShowError_When_Failing(bool isEditing, string problem, string expectedError)
    {
        // Arrange
        FakeWebsite api = new();
        NewsSubscriptionCardViewModel sut = CreateSut(api);
        sut.ApplyInitialModel(isEditing ? new NewsSubscriptionDto { Id = 99 } : null);
        sut.ToggleDay(Weekdays.Monday);
        api.Fail(problem);

        // Act
        (bool success, int? id) = await sut.SaveNewsConfigurationAsync();

        // Assert
        Assert.Equal((false, null, expectedError, false), (success, id, sut.NewsFeedback, sut.IsSaving));
        _toastMock.VerifyNoOtherCalls();
    }
}

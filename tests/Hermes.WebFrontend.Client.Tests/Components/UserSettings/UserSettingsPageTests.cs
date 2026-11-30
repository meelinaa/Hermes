using AngleSharp.Dom;
using Bunit;
using Hermes.WebFrontend.Client.ApiModels;
using Hermes.WebFrontend.Client.Services.Api;
using Hermes.WebFrontend.Client.Services.Notifications;
using Hermes.WebFrontend.Client.Services.User;
using Hermes.WebFrontend.Client.Tests.Infrastructure;
using Hermes.WebFrontend.Client.ViewModels;
using Microsoft.Extensions.DependencyInjection;
using Moq;
using Xunit;
using ProfilePage = Hermes.WebFrontend.Client.Pages.UserSettings;

namespace Hermes.WebFrontend.Client.Tests.Components.UserSettings;

/// <summary>
/// bUnit tests verifying that the parts of the profile page work together.
/// </summary>
public sealed class UserSettingsPageTests : BunitContext
{
    private readonly Mock<IUserApiClient> _api = new();

    public UserSettingsPageTests()
    {
        JSInterop.Mode = JSRuntimeMode.Loose;
        _api.Setup(api => api.GetUserProfileAsync(42, It.IsAny<CancellationToken>()))
            .ReturnsAsync(ApiResult<UserScopeDto>.Success(new UserScopeDto { UserId = 42, Name = "Erika", Email = "erika@test.de" }));
        _api.Setup(api => api.SendEmailVerificationCodeAsync(42, It.IsAny<CancellationToken>()))
            .ReturnsAsync(ApiResult<SendVerificationMailResponseDto>.Failure("Not sent"));
        Services.AddSingleton(new UserSettingsViewModel(
            _api.Object, new FakeWebsite(FakeWebsite.Erika).Session, new UserProfileRefreshStore(), Mock.Of<IToastNotificationService>()));
    }

    /// <summary>
    /// Tests that the button for saving always shows whether all required inputs are complete. It is not in the same
    /// component as the inputs, so it used to be outdated.
    /// </summary>
    [Fact]
    public void Button_Should_ShowWhetherInputsAreComplete()
    {
        // Arrange
        IRenderedComponent<ProfilePage> page = Render<ProfilePage>();
        Assert.True(IsActive());

        // Act & Assert: a new address needs the password
        page.Find("#pf-email").Input("new@test.de");
        Assert.False(IsActive());
        page.Find("#pf-current-pw").Input("secret");
        Assert.True(IsActive());

        // Act & Assert: the new password must meet the rules
        page.Find("#pf-new-pw").Input("short");
        Assert.False(IsActive());
        page.Find("#pf-new-pw").Input("New_Password_1!");
        Assert.True(IsActive());

        // Act & Assert: the name is required
        page.Find("#pf-name").Input("");
        Assert.False(IsActive());

        bool IsActive()
        {
            IElement button = page.Find(".user-profile-submit");
            Assert.Equal("Profil aktualisieren", button.TextContent.Trim());
            return !button.ClassList.Contains("user-profile-submit--inactive") && button.GetAttribute("aria-disabled") != "true";
        }
    }

    /// <summary>
    /// Tests that no passwords are left when the page is opened again (F12), e.g. after going back. Otherwise, the dialog
    /// would still be open with the password, so somebody else could delete the account with one click.
    /// </summary>
    [Fact]
    public async Task Passwords_Should_BeForgotten_When_PageIsClosed()
    {
        // Arrange
        IRenderedComponent<ProfilePage> page = Render<ProfilePage>();
        page.Find("#pf-current-pw").Input("secret");
        page.Find("#pf-new-pw").Input("New_Password_1!");
        page.Find(".user-profile-delete-account__btn").Click();
        page.Find("#delete-account-pw").Input("secret");
        page.Find(".user-profile-verify-btn--cta").Click();

        // Act
        await DisposeComponentsAsync();
        page = Render<ProfilePage>();

        // Assert
        Assert.Equal(("", ""), (page.Find("#pf-current-pw").GetAttribute("value"), page.Find("#pf-new-pw").GetAttribute("value")));
        Assert.Empty(page.FindAll(".hermes-dialog__header"));
        page.Find(".user-profile-delete-account__btn").Click();
        Assert.Equal("", page.Find("#delete-account-pw").GetAttribute("value"));
    }
}

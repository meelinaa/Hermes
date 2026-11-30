using Bunit;
using Hermes.WebFrontend.Client.ApiModels;
using Hermes.WebFrontend.Client.Components;
using Hermes.WebFrontend.Client.Pages;
using Hermes.WebFrontend.Client.Tests.Infrastructure;
using Hermes.WebFrontend.Client.ViewModels;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Hermes.WebFrontend.Client.Tests.Components;

/// <summary>
/// bUnit tests verifying that dialogs are closed together with their page, e.g. after going back. Most view models live as
/// long as the app, so the dialogs would otherwise be open again when the user comes back. The tests of the profile page
/// verify this for its dialogs.
/// </summary>
public sealed class PageDialogTests : BunitContext
{
    private readonly FakeWebsite _website = new();

    public PageDialogTests()
    {
        JSInterop.Mode = JSRuntimeMode.Loose;
        Services.AddHermesClientServices(new Uri("http://localhost/"));
        Services.AddSingleton(_website.Session);
        Services.ConfigureHttpClientDefaults(client => client.ConfigurePrimaryHttpMessageHandler(() => _website));
    }

    [Fact]
    public async Task Dialog_For_DeletingNewsletter_Should_CloseWithPage()
    {
        // Arrange
        NewsSettingsViewModel model = Services.GetRequiredService<NewsSettingsViewModel>();
        Render<NewsSettingsPanel>();
        model.AskBeforeDeleting(new NewsSubscriptionDto());

        // Act
        await DisposeComponentsAsync();

        // Assert
        Assert.Null(model.NewsletterToDelete);
    }

    [Fact]
    public async Task Dialog_For_SavingSearch_Should_CloseWithPage()
    {
        // Arrange
        LiveFeedViewModel model = Services.GetRequiredService<LiveFeedViewModel>();
        Render<LiveFeedPage>().Find(".live-feed-save-cta").Click();
        Assert.True(model.ShowSaveModal);

        // Act
        await DisposeComponentsAsync();

        // Assert
        Assert.False(model.ShowSaveModal);
    }
}

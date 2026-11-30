using Bunit;
using Bunit.TestDoubles;
using Hermes.WebFrontend.Client.Components.UI;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Hermes.WebFrontend.Client.Tests.Components.UI;

/// <summary>
/// bUnit tests verifying when <see cref="UnsavedChanges"/> asks whether changes should be discarded (F17). The browser tests
/// verify this with real pages, and what happens when they are reloaded.
/// </summary>
public sealed class UnsavedChangesTests : BunitContext
{
    private const string QUESTION = ".hermes-dialog__text";

    public UnsavedChangesTests() => JSInterop.Mode = JSRuntimeMode.Loose;

    private BunitNavigationManager Navigation => (BunitNavigationManager)Services.GetRequiredService<NavigationManager>();

    private bool _hasChanges;

    private IRenderedComponent<UnsavedChanges> RenderComponent(bool hasChanges)
    {
        _hasChanges = hasChanges;
        return Render<UnsavedChanges>(parameters => parameters.Add(component => component.HasChanges, () => _hasChanges));
    }

    private async Task OpenPageAsync(IRenderedComponent<UnsavedChanges> component, string path) =>
        await component.InvokeAsync(() => Navigation.NavigateTo(path));

    [Fact]
    public async Task Page_Should_OpenRightAway_When_ThereAreNoChanges()
    {
        // Arrange
        IRenderedComponent<UnsavedChanges> component = RenderComponent(hasChanges: false);

        // Act
        await OpenPageAsync(component, "/feed");

        // Assert
        Assert.Equal("http://localhost/feed", Navigation.Uri);
        Assert.Empty(component.FindAll(QUESTION));
    }

    /// <summary>
    /// Tests that the user decides whether to stay, and that they are asked again the next time.
    /// </summary>
    [Fact]
    public async Task Page_Should_OnlyOpen_When_UserDiscardsChanges()
    {
        // Arrange
        IRenderedComponent<UnsavedChanges> component = RenderComponent(hasChanges: true);

        // Act & Assert: stay
        await OpenPageAsync(component, "/feed");
        component.WaitForElement(QUESTION);
        component.Find(".hermes-dialog__button--primary").Click();
        Assert.Empty(component.FindAll(QUESTION));
        Assert.Equal("http://localhost/", Navigation.Uri);

        // Act & Assert: discard the changes
        await OpenPageAsync(component, "/home");
        component.WaitForElement(QUESTION);
        component.Find(".hermes-dialog__button--danger").Click();
        component.WaitForAssertion(() => Assert.Equal("http://localhost/home", Navigation.Uri));
    }

    /// <summary>
    /// Tests that the next page opens if the user has saved, even if this component has not been rendered since then.
    /// </summary>
    [Fact]
    public async Task Page_Should_Open_When_ChangesAreSaved()
    {
        // Arrange
        IRenderedComponent<UnsavedChanges> component = RenderComponent(hasChanges: true);
        _hasChanges = false;

        // Act
        await OpenPageAsync(component, "/feed");

        // Assert
        Assert.Equal("http://localhost/feed", Navigation.Uri);
    }
}

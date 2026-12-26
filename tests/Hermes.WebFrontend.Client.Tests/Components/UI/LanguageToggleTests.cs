namespace Hermes.WebFrontend.Client.Tests.Components.UI;

/// <summary>
/// Tests the button with the flag (<see cref="LanguageToggle"/>).
/// </summary>
public sealed class LanguageToggleTests : BunitContext
{
    [Fact]
    public void German_app_shows_the_German_flag_and_changes_to_English()
    {
        CheckToggle("de", "Sprache: Deutsch (Klicken zum Wechseln)", stripes: 3, next: "en");
    }

    [Fact]
    [English]
    public void English_app_shows_the_British_flag_and_changes_to_German()
    {
        CheckToggle("en", "Language: English (click to change)", stripes: 0, next: "de");
    }

    private void CheckToggle(string language, string label, int stripes, string next)
    {
        // Arrange
        JSRuntimeInvocationHandler change = JSInterop.SetupVoid("hermesLanguage.change", next).SetVoidResult();

        // Act
        IRenderedComponent<LanguageToggle> toggle = Render<LanguageToggle>();
        IElement button = toggle.Find("button");
        button.Click();

        // Assert
        Assert.Equal((label, label), (button.GetAttribute("aria-label"), button.GetAttribute("title")));
        Assert.Equal(language, toggle.Find("svg").GetAttribute("data-language"));
        Assert.Equal(stripes, toggle.FindAll("path[d$='h60v10H0z']").Count);
        Assert.Single(change.Invocations);
    }
}

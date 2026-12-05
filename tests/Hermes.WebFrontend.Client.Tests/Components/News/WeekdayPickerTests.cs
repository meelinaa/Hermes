namespace Hermes.WebFrontend.Client.Tests.Components.News;

/// <summary>
/// bUnit tests verifying weekday pill rendering, active state CSS classes, and toggle callbacks in <see cref="WeekdayPicker"/>.
/// </summary>
public sealed class WeekdayPickerTests : BunitContext
{
    [Fact]
    public void Renders_All_Seven_Weekdays_With_Labels()
    {
        // Arrange
        Dictionary<Weekdays, bool> dayActive = new()
        {
            [Weekdays.Monday] = true,
            [Weekdays.Tuesday] = false,
            [Weekdays.Wednesday] = false,
            [Weekdays.Thursday] = false,
            [Weekdays.Friday] = true,
            [Weekdays.Saturday] = false,
            [Weekdays.Sunday] = false
        };

        // Act
        IRenderedComponent<WeekdayPicker> cut = Render<WeekdayPicker>(parameters => parameters
            .Add(p => p.DayActive, dayActive)
            .Add(p => p.OnToggleDay, _ => { }));

        // Assert
        IReadOnlyList<AngleSharp.Dom.IElement> buttons = cut.FindAll("button.news-dow-pill");
        Assert.Equal(7, buttons.Count);
        Assert.Contains("Mo", cut.Markup, StringComparison.Ordinal);
        Assert.Contains("Fr", cut.Markup, StringComparison.Ordinal);
        Assert.Contains("So", cut.Markup, StringComparison.Ordinal);
    }

    /// <summary>
    /// Tests that the selected day is highlighted, and that screen readers know which days are selected (A11Y-13).
    /// </summary>
    [Fact]
    public void Applies_Active_Class_Only_To_Active_Days()
    {
        // Arrange
        Dictionary<Weekdays, bool> dayActive = new()
        {
            [Weekdays.Monday] = true,
            [Weekdays.Tuesday] = false,
            [Weekdays.Wednesday] = false,
            [Weekdays.Thursday] = false,
            [Weekdays.Friday] = false,
            [Weekdays.Saturday] = false,
            [Weekdays.Sunday] = false
        };

        // Act
        IRenderedComponent<WeekdayPicker> cut = Render<WeekdayPicker>(parameters => parameters
            .Add(p => p.DayActive, dayActive)
            .Add(p => p.OnToggleDay, _ => { }));

        // Assert
        IReadOnlyList<AngleSharp.Dom.IElement> activeButtons = cut.FindAll("button.news-dow-pill.active");
        Assert.Single(activeButtons);
        Assert.Contains("Mo", activeButtons[0].TextContent, StringComparison.Ordinal);
        Assert.Equal(
            ["true", "false", "false", "false", "false", "false", "false"],
            cut.FindAll("button.news-dow-pill").Select(button => button.GetAttribute("aria-pressed")));
    }

    [Fact]
    public void Clicking_Pill_Invokes_OnToggleDay()
    {
        // Arrange
        Weekdays? toggledDay = null;
        Dictionary<Weekdays, bool> dayActive = new();

        IRenderedComponent<WeekdayPicker> cut = Render<WeekdayPicker>(parameters => parameters
            .Add(p => p.DayActive, dayActive)
            .Add(p => p.OnToggleDay, d => toggledDay = d));

        // Act - Click on Friday (5th button)
        IReadOnlyList<AngleSharp.Dom.IElement> buttons = cut.FindAll("button.news-dow-pill");
        buttons[4].Click();

        // Assert
        Assert.Equal(Weekdays.Friday, toggledDay);
    }
}

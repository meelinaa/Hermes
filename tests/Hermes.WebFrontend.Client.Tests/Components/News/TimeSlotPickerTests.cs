using AngleSharp.Dom;
using Bunit;
using Hermes.WebFrontend.Client.ApiModels;
using Hermes.WebFrontend.Client.Components.News;
using Microsoft.AspNetCore.Components;
using Xunit;

namespace Hermes.WebFrontend.Client.Tests.Components.News;

/// <summary>
/// bUnit tests verifying time input rendering, editing, addition, and removal callbacks in <see cref="TimeSlotPicker"/>.
/// </summary>
public sealed class TimeSlotPickerTests : BunitContext
{
    [Fact]
    public void Renders_Initial_Time_Slots()
    {
        // Arrange & Act
        var cut = Render<TimeSlotPicker>(parameters => parameters
            .Add(p => p.SharedTimes, ["08:00", "14:30"])
            .Add(p => p.OnSetTime, (_, _) => { })
            .Add(p => p.OnAddTimeSlot, () => { })
            .Add(p => p.OnRemoveTimeSlot, _ => { }));

        // Assert
        var inputs = cut.FindAll("input[type='time']");
        Assert.Equal(2, inputs.Count);
        Assert.Equal("08:00", inputs[0].GetAttribute("value"));
        Assert.Equal("14:30", inputs[1].GetAttribute("value"));
        Assert.Equal(["Uhrzeit 1", "Uhrzeit 2"], inputs.Select(input => input.GetAttribute("aria-label")));
        Assert.Equal(
            ["Entfernen: Uhrzeit 1", "Entfernen: Uhrzeit 2"],
            FindButtons(cut, "Entfernen").Select(button => button.GetAttribute("aria-label")));
    }

    [Fact]
    public void Changing_Time_Input_Invokes_OnSetTime()
    {
        // Arrange
        int? editedIndex = null;
        string? editedValue = null;

        var cut = Render<TimeSlotPicker>(parameters => parameters
            .Add(p => p.SharedTimes, ["09:00"])
            .Add(p => p.OnSetTime, (index, val) =>
            {
                editedIndex = index;
                editedValue = val;
            })
            .Add(p => p.OnAddTimeSlot, () => { })
            .Add(p => p.OnRemoveTimeSlot, _ => { }));

        // Act
        var input = cut.Find("input[type='time']");
        input.Change("11:45");

        // Assert
        Assert.Equal(0, editedIndex);
        Assert.Equal("11:45", editedValue);
    }

    [Fact]
    public void Clicking_Add_Button_Invokes_OnAddTimeSlot()
    {
        // Arrange
        bool addInvoked = false;

        var cut = Render<TimeSlotPicker>(parameters => parameters
            .Add(p => p.SharedTimes, ["09:00"])
            .Add(p => p.OnSetTime, (_, _) => { })
            .Add(p => p.OnAddTimeSlot, () => addInvoked = true)
            .Add(p => p.OnRemoveTimeSlot, _ => { }));

        // Act
        Assert.Single(FindButtons(cut, "+ weitere Zeit")).Click();

        // Assert
        Assert.True(addInvoked);
    }

    [Theory]
    [InlineData(NewsletterSubscriptionLimitConstants.MAX_SEND_TIMES - 1, true)]
    [InlineData(NewsletterSubscriptionLimitConstants.MAX_SEND_TIMES, false)]
    public void Add_Button_Is_Replaced_By_Hint_When_Limit_Is_Reached(int timeCount, bool canAdd)
    {
        // Arrange & Act
        var cut = Render<TimeSlotPicker>(parameters => parameters
            .Add(p => p.SharedTimes, Enumerable.Range(0, timeCount).Select(minute => $"08:{minute:00}").ToList())
            .Add(p => p.OnSetTime, (_, _) => { })
            .Add(p => p.OnAddTimeSlot, () => { })
            .Add(p => p.OnRemoveTimeSlot, _ => { }));

        // Assert
        Assert.Equal(canAdd, FindButtons(cut, "+ weitere Zeit").Count == 1);
        Assert.Equal(!canAdd, cut.Markup.Contains("Mehr als 24 Zeiten pro Abo sind nicht möglich."));
    }

    [Fact]
    public void Clicking_Remove_Button_Invokes_OnRemoveTimeSlot()
    {
        // Arrange
        int? removedIndex = null;

        var cut = Render<TimeSlotPicker>(parameters => parameters
            .Add(p => p.SharedTimes, ["08:00", "12:00"])
            .Add(p => p.OnSetTime, (_, _) => { })
            .Add(p => p.OnAddTimeSlot, () => { })
            .Add(p => p.OnRemoveTimeSlot, idx => removedIndex = idx));

        // Act
        List<IElement> removeButtons = FindButtons(cut, "Entfernen");
        Assert.Equal(2, removeButtons.Count);
        removeButtons[1].Click();

        // Assert
        Assert.Equal(1, removedIndex);
    }

    private static List<IElement> FindButtons(IRenderedComponent<TimeSlotPicker> component, string text) =>
        [.. component.FindAll("button").Where(button => button.TextContent.Trim() == text)];
}

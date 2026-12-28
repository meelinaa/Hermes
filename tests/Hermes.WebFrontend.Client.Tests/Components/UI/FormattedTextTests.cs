namespace Hermes.WebFrontend.Client.Tests.Components.UI;

/// <summary>
/// Tests the sentences with links and emphasized words (<see cref="FormattedText"/>).
/// </summary>
public sealed class FormattedTextTests : BunitContext
{
    private static readonly string[] _contents = ["<b>zero</b>", "<i>one</i>"];

    /// <summary>
    /// Tests that each placeholder gets its content, in any order. Other languages can have another word order.
    /// </summary>
    [Theory]
    [InlineData("From {0} to {1}.", "From <b>zero</b> to <i>one</i>.")]
    [InlineData("{1}: from {0}", "<i>one</i>: from <b>zero</b>")]
    [InlineData("<{0}>", "&lt;<b>zero</b>&gt;")]
    [InlineData("Nothing", "Nothing")]
    public void Placeholders_are_replaced(string text, string expected)
    {
        IRenderedComponent<FormattedText> sentence = Render<FormattedText>(parameters => parameters
            .Add(component => component.Text, text)
            .Add(component => component.ChildContent, (int position) => builder => builder.AddMarkupContent(0, _contents[position])));

        Assert.Equal(expected, sentence.Markup);
    }

    /// <summary>
    /// Tests that no space appears before the punctuation behind a link.
    /// </summary>
    [Fact]
    public void Sentences_have_no_additional_spaces()
    {
        IRenderedComponent<TimeSlotPicker> picker = Render<TimeSlotPicker>(parameters => parameters.Add(component => component.SharedTimes, ["08:00"]));

        Assert.Equal(
            "Die folgenden Zeiten gelten für alle aktiven Sende-Tage, in der Zeitzone aus deinem Profil. Du kannst mehrere Uhrzeiten hinzufügen.",
            picker.Find("p").TextContent.Trim());
        Assert.Equal("/user-settings", picker.Find("p a").GetAttribute("href"));
    }
}

using Hermes.WebFrontend.Client.ApiModels.Enums;
using Hermes.WebFrontend.Client.ViewModels;
using Xunit;

namespace Hermes.WebFrontend.Client.Tests.ViewModels;

/// <summary>
/// Unit tests verifying how <see cref="NewsletterInput"/> checks what the user enters for a newsletter.
/// </summary>
public sealed class NewsletterInputTests
{
    private static readonly Dictionary<Weekdays, bool> _monday = new() { [Weekdays.Sunday] = false, [Weekdays.Monday] = true };

    /// <summary>
    /// Tests that the inputs are converted and sorted. Empty parts do not count.
    /// </summary>
    [Fact]
    public void Check_Should_ConvertInputs()
    {
        // Arrange
        Dictionary<Weekdays, bool> weekdays = new() { [Weekdays.Sunday] = true, [Weekdays.Monday] = true, [Weekdays.Friday] = false };

        // Act
        (NewsletterInput? input, string? error) = NewsletterInput.Check(
            " Klima , Deutsche Bahn;; ", weekdays, ["18:30", "", "08:00:00", null, "18:30:59"]);

        // Assert
        Assert.Null(error);
        Assert.Equal(["Klima", "Deutsche Bahn"], input!.Keywords!);
        Assert.Equal([Weekdays.Monday, Weekdays.Sunday], input.Weekdays);
        Assert.Equal([new TimeOnly(8, 0), new TimeOnly(18, 30)], input.Times);
    }

    /// <summary>
    /// Tests that keywords are optional.
    /// </summary>
    [Theory]
    [InlineData("")]
    [InlineData(" , ; ")]
    public void Check_Should_ReturnNoKeywords_When_ThereAreNone(string keywords)
    {
        Assert.Null(NewsletterInput.Check(keywords, _monday, ["08:00"]).Input!.Keywords);
    }

    /// <summary>
    /// Tests that the user learns what to change instead of only that something is wrong (F17). An invalid time used to
    /// cause an exception, which replaced the page.
    /// </summary>
    [Theory]
    [InlineData("", false, "08:00", "Wähle mindestens einen Sende-Tag aus.")]
    [InlineData("", true, "", "Gib mindestens eine Uhrzeit an.")]
    [InlineData("", true, "8:00", "„8:00“ ist keine gültige Uhrzeit.")]
    [InlineData("", true, "24:00", "„24:00“ ist keine gültige Uhrzeit.")]
    public void Check_Should_ReturnMessage_When_ScheduleIsNotValid(string keywords, bool isMondaySelected, string time, string expectedError)
    {
        (NewsletterInput? input, string? error) = NewsletterInput.Check(
            keywords, new Dictionary<Weekdays, bool> { [Weekdays.Monday] = isMondaySelected }, [time]);

        Assert.Equal((null, expectedError), (input, error));
    }

    /// <summary>
    /// Tests the limits of the API for keywords.
    /// </summary>
    [Theory]
    [InlineData(20, 100, null)]
    [InlineData(21, 1, "Es sind höchstens 20 Schlagworte möglich.")]
    [InlineData(1, 101, "Ein Schlagwort darf höchstens 100 Zeichen lang sein. Trenne mehrere mit Kommas.")]
    public void Check_Should_LimitKeywords(int count, int length, string? expectedError)
    {
        string keywords = string.Join(',', Enumerable.Repeat(new string('x', length), count));

        Assert.Equal(expectedError, NewsletterInput.Check(keywords, _monday, ["08:00"]).Error);
    }
}

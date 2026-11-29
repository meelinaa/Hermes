using AngleSharp.Dom;
using Bunit;
using Hermes.WebFrontend.Client.Components.Auth;
using Hermes.WebFrontend.Client.Services.Auth;
using Xunit;

namespace Hermes.WebFrontend.Client.Tests.Components;

/// <summary>
/// Tests the rules for new passwords and how they are shown.
/// </summary>
public sealed class PasswordRuleListTests : BunitContext
{
    /// <summary>
    /// Tests that the list marks the rules that are met. Only a password that meets all of them is accepted.
    /// </summary>
    [Theory]
    [InlineData("short", "", false)]
    [InlineData("lowercase1!", "mind. 8 Zeichen|mindestens eine Zahl|mindestens ein Symbol", false)]
    [InlineData("UPPERCASE1!", "mind. 8 Zeichen|mindestens eine Zahl|mindestens ein Symbol", false)]
    [InlineData("NoDigitsSymbol!", "mind. 8 Zeichen|Groß- und Kleinbuchstaben|mindestens ein Symbol", false)]
    [InlineData("NoSymbol123", "mind. 8 Zeichen|Groß- und Kleinbuchstaben|mindestens eine Zahl", false)]
    [InlineData("Valid1!", "Groß- und Kleinbuchstaben|mindestens eine Zahl|mindestens ein Symbol", false)]
    [InlineData("          ", "mind. 8 Zeichen", false)]
    [InlineData(" Valid12! ", "mind. 8 Zeichen|Groß- und Kleinbuchstaben|mindestens eine Zahl|mindestens ein Symbol", true)]
    public void List_Should_MarkMetRules(string password, string expectedMetRules, bool isAccepted)
    {
        IRenderedComponent<PasswordRuleList> list = Render<PasswordRuleList>(parameters => parameters.Add(p => p.Password, password));

        IEnumerable<string> met = list.FindAll("li").Where(li => li.ClassList.Contains("hermes-reg-rule--ok")).Select(li => li.TextContent);
        Assert.Equal(expectedMetRules, string.Join("|", met));
        Assert.Equal(4, list.FindAll("li").Count);
        Assert.Equal(isAccepted, PasswordRules.AreMet(password));
    }

    /// <summary>
    /// Tests that the maximum length of 72 bytes only appears when it is exceeded (M5). An umlaut has two bytes.
    /// </summary>
    [Theory]
    [InlineData(68, 0, true)]
    [InlineData(69, 0, false)]
    [InlineData(0, 34, true)]
    [InlineData(0, 35, false)]
    public void List_Should_ShowMaximumLength_When_PasswordIsTooLong(int letters, int umlauts, bool isAccepted)
    {
        string password = "Aa1!" + new string('x', letters) + new string('ä', umlauts);

        IRenderedComponent<PasswordRuleList> list = Render<PasswordRuleList>(parameters => parameters.Add(p => p.Password, password));

        Assert.Equal(isAccepted, PasswordRules.AreMet(password));
        Assert.Equal(isAccepted ? 0 : 1, list.FindAll("li").Count(li => li.TextContent.StartsWith("höchstens 72 Zeichen") && !li.ClassList.Contains("hermes-reg-rule--ok")));
    }

    /// <summary>
    /// Tests that there is no list before a password is entered.
    /// </summary>
    [Fact]
    public void List_Should_BeEmpty_When_PasswordIsEmpty() =>
        Assert.Empty(Render<PasswordRuleList>(parameters => parameters.Add(p => p.Password, string.Empty)).FindAll("ul"));
}

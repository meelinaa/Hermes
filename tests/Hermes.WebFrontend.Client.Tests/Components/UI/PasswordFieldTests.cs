using AngleSharp.Dom;
using Bunit;
using Hermes.WebFrontend.Client.Components.UI;
using Xunit;

namespace Hermes.WebFrontend.Client.Tests.Components.UI;

/// <summary>
/// bUnit tests verifying when <see cref="PasswordField"/> shows the password and how it describes problems.
/// </summary>
public sealed class PasswordFieldTests : BunitContext
{
    private string? _entered;

    private IRenderedComponent<PasswordField> RenderField(
        string value = "", bool preventAutofill = false, string? hint = null, string? error = null) =>
        Render<PasswordField>(parameters => parameters
            .Add(field => field.Id, "pw")
            .Add(field => field.Label, "Password")
            .Add(field => field.Value, value)
            .Add(field => field.ValueChanged, entered => _entered = entered)
            .Add(field => field.PreventAutofill, preventAutofill)
            .Add(field => field.Hint, hint)
            .Add(field => field.Error, error));

    private static IElement Input(IRenderedComponent<PasswordField> field) => field.Find("input#pw");

    /// <summary>
    /// Tests that the password is only visible on request, and hidden again after the field was cleared, e.g. after saving.
    /// </summary>
    [Fact]
    public void Password_Should_OnlyBeVisible_When_Requested()
    {
        // Act & Assert: hidden at first
        IRenderedComponent<PasswordField> field = RenderField(value: "secret");
        Assert.Equal("password", Input(field).GetAttribute("type"));

        // Act & Assert: visible
        field.Find("button").Click();
        Assert.Equal("text", Input(field).GetAttribute("type"));
        Assert.Equal("Passwort verbergen", field.Find("button").GetAttribute("aria-label"));

        // Act & Assert: hidden again
        field.Render(parameters => parameters.Add(f => f.Value, ""));
        Assert.Equal("password", Input(field).GetAttribute("type"));
    }

    /// <summary>
    /// Tests that browsers cannot fill in a password that confirms a change, but users can always enter it. Browsers do not
    /// fill in read-only fields.
    /// </summary>
    [Fact]
    public void Field_Should_BeReadOnly_Until_Used()
    {
        // Act & Assert: read-only
        IRenderedComponent<PasswordField> field = RenderField(preventAutofill: true);
        Assert.Equal((true, "off"), (Input(field).HasAttribute("readonly"), Input(field).GetAttribute("autocomplete")));

        // Act & Assert: entering a password
        Input(field).Focus();
        Assert.False(Input(field).HasAttribute("readonly"));
        Input(field).Input("secret");
        Assert.Equal("secret", _entered);
        field.Render(parameters => parameters.Add(f => f.Value, "secret"));
        Input(field).Blur();
        Assert.False(Input(field).HasAttribute("readonly"));

        // Act & Assert: cleared, e.g. after saving
        field.Render(parameters => parameters.Add(f => f.Value, ""));
        Assert.True(Input(field).HasAttribute("readonly"));
    }

    /// <summary>
    /// Tests that other fields are for a new password, so password managers can suggest one.
    /// </summary>
    [Fact]
    public void Field_Should_AllowSuggestions_For_NewPassword()
    {
        // Act
        IElement input = Input(RenderField());

        // Assert
        Assert.Equal((false, "new-password"), (input.HasAttribute("readonly"), input.GetAttribute("autocomplete")));
    }

    /// <summary>
    /// Tests that screen readers read the hint and the error together with the field.
    /// </summary>
    [Theory]
    [InlineData(null, null, null)]
    [InlineData("Hint", null, "Hint")]
    [InlineData(null, "Error", "Error")]
    [InlineData("Hint", "Error", "Hint, Error")]
    public void Field_Should_BeDescribed_By_HintAndError(string? hint, string? error, string? expected)
    {
        // Act
        IRenderedComponent<PasswordField> field = RenderField(hint: hint, error: error);

        // Assert
        IEnumerable<string>? descriptions = Input(field).GetAttribute("aria-describedby")?.Split(' ').Select(id => field.Find("#" + id).TextContent);
        Assert.Equal(expected, descriptions is null ? null : string.Join(", ", descriptions));
        Assert.Equal(error is null ? null : "true", Input(field).GetAttribute("aria-invalid"));
    }
}

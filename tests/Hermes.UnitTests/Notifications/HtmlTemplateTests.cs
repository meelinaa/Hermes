using Hermes.Notifications.Adapters.Outbound.Rendering.Builders;
using Xunit;

namespace Hermes.UnitTests.Notifications;

/// <summary>
/// Contains unit tests for <see cref="HtmlTemplate"/>.
/// </summary>
public sealed class HtmlTemplateTests
{
    [Fact]
    public void Read_Should_ReturnTemplate() =>
        Assert.Contains("{{VERIFICATION_CODE}}", HtmlTemplate.Read("Verification.html"));

    [Fact]
    public void Read_Should_Throw_When_TemplateIsMissing()
    {
        InvalidOperationException exception = Assert.Throws<InvalidOperationException>(() => HtmlTemplate.Read("Missing.html"));

        Assert.Contains("Missing.html", exception.Message);
    }

    /// <summary>
    /// Tests that each placeholder is filled once and all values are encoded. Missing values become empty.
    /// </summary>
    [Fact]
    public void Fill_Should_ReplaceAndEncodeEachPlaceholderOnce()
    {
        string result = HtmlTemplate.Fill("<p>{{A}} {{B_2}} {{A}} {{EMPTY}}|</p>", new Dictionary<string, string?>
        {
            ["A"] = "{{B_2}} & <b>",
            ["B_2"] = "{{A}}",
            ["EMPTY"] = null,
        });

        Assert.Equal("<p>{{B_2}} &amp; &lt;b&gt; {{A}} {{B_2}} &amp; &lt;b&gt; |</p>", result);
    }

    /// <summary>
    /// Tests that a placeholder without a value is an error instead of visible text in a mail.
    /// </summary>
    [Fact]
    public void Fill_Should_Throw_When_ValueIsMissing()
    {
        InvalidOperationException exception = Assert.Throws<InvalidOperationException>(
            () => HtmlTemplate.Fill("{{TITLE}} {{UNKNOWN}}", new Dictionary<string, string?> { ["TITLE"] = "Title" }));

        Assert.Contains("{{UNKNOWN}}", exception.Message);
    }
}

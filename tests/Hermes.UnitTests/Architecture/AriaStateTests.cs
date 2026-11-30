using System.Text.RegularExpressions;
using Hermes.UnitTests.TestHelpers;
using Xunit;

namespace Hermes.UnitTests.Architecture;

/// <summary>
/// Verifies how components tell screen readers the state of elements, e.g. whether a button is pressed (A11Y-13).
/// </summary>
public sealed class AriaStateTests
{
    /// <summary>
    /// Tests that states are texts. Blazor leaves out attributes with the value false, and they are empty if it is true.
    /// Neither says anything to screen readers, which need "true" or "false". axe does not notice this.
    /// </summary>
    [Fact]
    public void AriaStates_Should_BeTexts()
    {
        IEnumerable<string> states =
            from file in RepositoryFiles.Find("*.razor", "src")
            from Match attribute in Regex.Matches(
                RepositoryFiles.Read(file),
                "aria-(atomic|busy|checked|disabled|expanded|hidden|invalid|modal|pressed|readonly|required|selected)=\"@(?!\\(.* \\? .*\"true\")")
            select $"{file}: {attribute.Value}";

        Assert.Empty(states);
    }
}

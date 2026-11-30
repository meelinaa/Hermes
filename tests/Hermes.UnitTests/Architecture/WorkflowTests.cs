using System.Text.RegularExpressions;
using Hermes.UnitTests.TestHelpers;
using Xunit;

namespace Hermes.UnitTests.Architecture;

/// <summary>
/// Tests the workflows of GitHub Actions.
/// </summary>
public sealed partial class WorkflowTests
{
    /// <summary>
    /// Tests that all actions have a fixed commit (M29). Branches and tags can be moved to other code. In March 2026,
    /// attackers did this with trivy-action. The comment shows the version.
    /// </summary>
    [Fact]
    public void Actions_Should_HaveFixedCommit()
    {
        List<string> actions =
        [
            .. RepositoryFiles.Find("*.yml", ".github/workflows")
                .SelectMany(file => Action().Matches(RepositoryFiles.Read(file)))
                .Select(match => match.Groups["action"].Value)
        ];

        Assert.NotEmpty(actions);
        Assert.All(actions, action => Assert.Matches(@"^[\w./-]+@[0-9a-f]{40} # v\d+\.\d+\.\d+$", action));
    }

    [GeneratedRegex(@"^ *(- )?uses: *(?<action>.*)$", RegexOptions.Multiline)]
    private static partial Regex Action();
}

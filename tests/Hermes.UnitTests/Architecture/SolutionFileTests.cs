using System.Text.RegularExpressions;
using System.Xml.Linq;
using Hermes.UnitTests.TestHelpers;
using Xunit;

namespace Hermes.UnitTests.Architecture;

/// <summary>
/// Tests that both solution files contain and build all projects (M28). In Debug, Hermes.slnx did not build the unit and
/// integration tests, so "dotnet test Hermes.slnx" skipped them.
/// </summary>
public sealed class SolutionFileTests
{
    private static readonly IEnumerable<string> _projects = RepositoryFiles.Find("*.csproj", "src", "tests");

    [Fact]
    public void Slnx_Should_BuildAllProjects()
    {
        XDocument solution = XDocument.Parse(RepositoryFiles.Read("Hermes.slnx"));

        Assert.Equal(
            _projects,
            solution.Descendants("Project").Select(project => project.Attribute("Path")!.Value).Order(StringComparer.Ordinal));
        Assert.Empty(solution.Descendants("Build"));
    }

    [Fact]
    public void Sln_Should_BuildAllProjects()
    {
        string solution = RepositoryFiles.Read("Hermes.sln");
        MatchCollection projects = Regex.Matches(solution, """^Project.* = "[^"]+", "([^"]+csproj)", "([^"]+)"$""", RegexOptions.Multiline);

        Assert.Equal(
            _projects,
            projects.Select(project => project.Groups[1].Value.Replace('\\', '/')).Order(StringComparer.Ordinal));
        Assert.All(
            from project in projects from configuration in new[] { "Debug", "Release" } select $"{project.Groups[2].Value}.{configuration}|Any CPU.Build.0",
            build => Assert.Contains(build, solution));
    }
}

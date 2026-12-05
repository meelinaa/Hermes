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

    /// <summary>
    /// Tests that the folders of the solution are the folders on disk, "src" and "tests". Folders with other names, e.g.
    /// "Core" or "Running Apps", showed a different structure in Visual Studio than in the repository.
    /// </summary>
    [Fact]
    public void Slnx_Should_UseFoldersOnDisk()
    {
        XDocument solution = XDocument.Parse(RepositoryFiles.Read("Hermes.slnx"));

        Assert.Equal(["/src/", "/tests/"], solution.Root!.Elements("Folder").Select(folder => folder.Attribute("Name")!.Value));
        Assert.Empty(solution.Root.Elements("Project"));
        Assert.All(solution.Root.Elements("Folder"), folder => Assert.All(
            folder.Elements("Project"),
            project => Assert.StartsWith(folder.Attribute("Name")!.Value.Trim('/') + "/", project.Attribute("Path")!.Value)));
    }

    /// <summary>
    /// Tests the same for Hermes.sln: only the folders "src" and "tests", and each project in the folder that contains it on
    /// disk.
    /// </summary>
    [Fact]
    public void Sln_Should_UseFoldersOnDisk()
    {
        string solution = RepositoryFiles.Read("Hermes.sln");
        Dictionary<string, string> folders = Regex.Matches(
                solution, """^Project\("\{2150E333-8FDC-42A3-9474-1A3956D46DE8\}"\) = "([^"]+)", "[^"]+", "(\{[^}]+\})"$""", RegexOptions.Multiline)
            .ToDictionary(folder => folder.Groups[2].Value, folder => folder.Groups[1].Value);
        Dictionary<string, string> parents = Regex.Matches(solution, @"^\t\t(\{[^}]+\}) = (\{[^}]+\})$", RegexOptions.Multiline)
            .ToDictionary(nested => nested.Groups[1].Value, nested => nested.Groups[2].Value);
        MatchCollection projects = Regex.Matches(solution, """^Project.* = "[^"]+", "([^"]+csproj)", "([^"]+)"$""", RegexOptions.Multiline);

        Assert.Equal(["src", "tests"], folders.Values.Order(StringComparer.Ordinal));
        Assert.All(projects, project => Assert.Equal(
            project.Groups[1].Value.Split('\\')[0],
            folders[parents[project.Groups[2].Value]]));
    }
}

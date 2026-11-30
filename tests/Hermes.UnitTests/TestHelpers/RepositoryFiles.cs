namespace Hermes.UnitTests.TestHelpers;

/// <summary>
/// Reads files of the repository that are not part of the compiled code, e.g. settings and Docker files.
/// </summary>
internal static class RepositoryFiles
{
    /// <param name="path">The folders and the file name, starting at the main folder of the repository.</param>
    public static string Read(params string[] path) =>
        File.ReadAllText(Path.Combine([FindMainFolder(), .. path])).ReplaceLineEndings("\n");

    /// <summary>
    /// Reads all source files of a project whose name ends like this, e.g. ".razor", without build output or libraries.
    /// </summary>
    /// <param name="project">The name of a project in the folder "src".</param>
    /// <param name="ending">The end of the file name.</param>
    /// <returns>The file names and contents.</returns>
    public static Dictionary<string, string> ReadAll(string project, string ending)
    {
        string folder = Path.Combine(FindMainFolder(), "src", project);
        return Directory.EnumerateFiles(folder, "*" + ending, SearchOption.AllDirectories)
            .Where(file => !Path.GetRelativePath(folder, file).Split(Path.DirectorySeparatorChar).Intersect(["bin", "obj", "lib"]).Any())
            .ToDictionary(file => Path.GetFileName(file), File.ReadAllText);
    }

    /// <returns>All projects, e.g. "src/Hermes.Api/Hermes.Api.csproj", in alphabetical order.</returns>
    public static IEnumerable<string> GetProjects() =>
        new[] { "src", "tests" }
            .SelectMany(folder => Directory.EnumerateFiles(Path.Combine(FindMainFolder(), folder), "*.csproj", SearchOption.AllDirectories))
            .Select(project => Path.GetRelativePath(FindMainFolder(), project).Replace('\\', '/'))
            .Order(StringComparer.Ordinal);

    private static string FindMainFolder()
    {
        for (DirectoryInfo? directory = new(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            if (File.Exists(Path.Combine(directory.FullName, "Hermes.sln")))
                return directory.FullName;
        }

        throw new DirectoryNotFoundException($"No folder with Hermes.sln above {AppContext.BaseDirectory}.");
    }
}

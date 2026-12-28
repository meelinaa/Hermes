namespace Hermes.UnitTests.TestHelpers;

/// <summary>
/// Finds and reads files that are not part of the compiled code, e.g. settings, Docker files, and documents. All paths start
/// at the main folder of the repository.
/// </summary>
internal static class RepositoryFiles
{
    /// <param name="path">The folders and the file name.</param>
    public static string Read(params string[] path) =>
        File.ReadAllText(Path.Combine([FindMainFolder(), .. path])).ReplaceLineEndings("\n");

    /// <param name="text">The new text of the file.</param>
    /// <param name="path">The folders and the file name.</param>
    public static void Write(string text, params string[] path) =>
        File.WriteAllText(Path.Combine([FindMainFolder(), .. path]), text);

    /// <summary>
    /// Reads all source files of a project whose name ends like this, e.g. ".razor", without build output or libraries.
    /// </summary>
    /// <param name="project">The name of a project in the folder "src".</param>
    /// <param name="ending">The end of the file name.</param>
    /// <returns>The file names and contents.</returns>
    public static Dictionary<string, string> ReadAll(string project, string ending) =>
        Find("*" + ending, "src/" + project).ToDictionary(file => Path.GetFileName(file), file => Read(file));

    /// <param name="name">The file name. "*" stands for any text, e.g. "*.md".</param>
    /// <param name="folders">Where to search, including all subfolders.</param>
    /// <returns>The paths in alphabetical order, e.g. "src/Hermes.Api/README.md", without build output or libraries.</returns>
    public static IEnumerable<string> Find(string name, params string[] folders)
    {
        string mainFolder = FindMainFolder();
        return folders
            .SelectMany(folder => Directory.EnumerateFiles(Path.Combine(mainFolder, folder), name, SearchOption.AllDirectories))
            .Select(file => Path.GetRelativePath(mainFolder, file).Replace('\\', '/'))
            .Where(file => !file.Split('/').Intersect(["bin", "obj", "lib"]).Any())
            .Order(StringComparer.Ordinal);
    }

    /// <returns>Whether this file or folder exists. Upper and lower case matter, as on GitHub and Linux.</returns>
    public static bool Exists(string path)
    {
        string current = FindMainFolder();
        string relativePath = Path.GetRelativePath(current, Path.TrimEndingDirectorySeparator(Path.Combine(current, path)));
        foreach (string part in relativePath.Split(Path.DirectorySeparatorChar))
        {
            if (!Directory.EnumerateFileSystemEntries(current).Any(entry => Path.GetFileName(entry) == part))
                return false;
            current = Path.Combine(current, part);
        }

        return true;
    }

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

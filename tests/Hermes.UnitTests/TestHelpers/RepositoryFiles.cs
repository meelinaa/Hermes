namespace Hermes.UnitTests.TestHelpers;

/// <summary>
/// Reads files of the repository that are not part of the compiled code, e.g. settings and Docker files.
/// </summary>
internal static class RepositoryFiles
{
    /// <param name="path">The folders and the file name, starting at the main folder of the repository.</param>
    public static string Read(params string[] path) =>
        File.ReadAllText(Path.Combine([FindMainFolder(), .. path])).ReplaceLineEndings("\n");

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

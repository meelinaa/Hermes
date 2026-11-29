using System.Text.RegularExpressions;
using Hermes.Infrastructure.Adapters.Outbound.Persistence.Data;
using Xunit;

namespace Hermes.UnitTests.Architecture;

/// <summary>
/// Verifies the parts of the Docker Compose files that must not change by accident.
/// </summary>
public sealed class DockerComposeTests
{
    /// <summary>
    /// Tests that both Compose files use the MySQL version that the code is built for. The integration tests get their
    /// image from the same version, so queries run on the version they were tested with.
    /// </summary>
    [Theory]
    [InlineData("docker-compose.yml")]
    [InlineData("docker-compose.infra.yml")]
    public void MySqlImage_Should_MatchPinnedVersion(string fileName)
    {
        IEnumerable<string> images = Regex.Matches(ReadComposeFile(fileName), @"^\s+image:\s*(mysql\S*)", RegexOptions.Multiline)
            .Select(match => match.Groups[1].Value);

        Assert.Equal([$"mysql:{HermesMySqlServerVersionConstants.PinnedMysql84.Version.ToString(2)}"], images);
    }

    /// <summary>
    /// Tests that each Compose file sets its own project name. Without one, Compose uses the folder name "docker", and
    /// "--remove-orphans" deletes the containers of other projects with that name.
    /// The volume names must stay the same. With a new name, MySQL would start with an empty database.
    /// </summary>
    [Theory]
    [InlineData("docker-compose.yml", "hermes", "docker_hermes_data")]
    [InlineData("docker-compose.infra.yml", "hermes-dev", "hermes_data")]
    public void ComposeFile_Should_HaveOwnProjectName_AndKeepVolumeName(string fileName, string projectName, string volumeName)
    {
        string compose = ReadComposeFile(fileName);

        Assert.Equal(projectName, Regex.Match(compose, @"^name:\s*(\S+)", RegexOptions.Multiline).Groups[1].Value);
        Assert.Equal(
            volumeName,
            Regex.Match(compose, @"^volumes:\s*\n\s+hermes_data:\s*\n(?:\s+#.*\n)*\s+name:\s*(\S+)", RegexOptions.Multiline).Groups[1].Value);
    }

    /// <summary>
    /// Tests that the API and the worker get the same news settings. Without a key, live searches or newsletters would fail.
    /// If only one of them used demo mode, users would see a mix of made-up and real news. Demo mode must be off by default.
    /// Keys from an older .env file (NEWS_DATA_IO_KEY) must still work.
    /// </summary>
    [Fact]
    public void ApiAndWorker_Should_GetSameNewsSettings()
    {
        string compose = ReadComposeFile("docker-compose.yml");

        foreach (string service in new[] { "hermes-api", "hermes-worker" })
        {
            string settings = Regex.Match(compose, $@"^  {service}:\n(?:(?:    .*)?\n)+", RegexOptions.Multiline).Value;
            Assert.Contains("- NewsApi__Key=${NEWS_API_KEY:-${NEWS_DATA_IO_KEY:-}}\n", settings);
            Assert.Contains("- NewsApi__DemoMode=${NEWS_DEMO_MODE:-false}\n", settings);
        }

        Assert.Contains("\nNEWS_DEMO_MODE=false\n", ReadComposeFile(".env.example"));
    }

    private static string ReadComposeFile(string fileName) =>
        File.ReadAllText(Path.Combine(FindRepositoryRoot(), "deploy", "docker", fileName)).ReplaceLineEndings("\n");

    private static string FindRepositoryRoot()
    {
        for (DirectoryInfo? directory = new(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            if (File.Exists(Path.Combine(directory.FullName, "Hermes.sln")))
                return directory.FullName;
        }

        throw new DirectoryNotFoundException($"No folder with Hermes.sln above {AppContext.BaseDirectory}.");
    }
}

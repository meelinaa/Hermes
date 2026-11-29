using System.Text.RegularExpressions;
using Hermes.Infrastructure.Adapters.Outbound.Persistence.Data;
using Xunit;

namespace Hermes.UnitTests.Architecture;

/// <summary>
/// Verifies that Docker Compose uses the MySQL version that the code is built for. The integration tests get their image
/// from the same version, so queries run on the version they were tested with.
/// </summary>
public sealed class DockerComposeTests
{
    /// <summary>
    /// Tests that both Compose files use the pinned MySQL version.
    /// </summary>
    [Theory]
    [InlineData("docker-compose.yml")]
    [InlineData("docker-compose.infra.yml")]
    public void MySqlImage_Should_MatchPinnedVersion(string fileName)
    {
        string compose = File.ReadAllText(Path.Combine(FindRepositoryRoot(), "deploy", "docker", fileName));

        IEnumerable<string> images = Regex.Matches(compose, @"^\s+image:\s*(mysql\S*)", RegexOptions.Multiline)
            .Select(match => match.Groups[1].Value);

        Assert.Equal([$"mysql:{HermesMySqlServerVersionConstants.PinnedMysql84.Version.ToString(2)}"], images);
    }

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

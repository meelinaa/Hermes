using Hermes.Infrastructure.Adapters.Outbound.Persistence.Data;

namespace Hermes.IntegrationTests.Infrastructure;

/// <summary>
/// The MySQL image for all integration tests. It matches the version that the code is built for. A unit test checks that
/// Docker Compose uses the same version.
/// </summary>
internal static class MySqlTestImage
{
    public static string Name { get; } = $"mysql:{HermesMySqlServerVersionConstants.PinnedMysql84.Version.ToString(2)}";
}

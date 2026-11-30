using Microsoft.EntityFrameworkCore;

namespace Hermes.Infrastructure.Adapters.Outbound.Persistence.Data;

/// <summary>
/// The version of MySQL that Hermes needs. EF Core always creates SQL for this one, so it is the same in the tests and in
/// production. This also needs no connection on startup, unlike finding out the version of the server.
/// </summary>
/// <remarks>
/// The integration tests use the matching Docker image, and a unit test checks that Docker Compose does too.
/// </remarks>
public static class HermesMySqlServerVersionConstants
{
    /// <summary>
    /// Gets the capability version matching MySQL 8.4 without database round-trips.
    /// </summary>
    public static ServerVersion PinnedMysql84 { get; } = ServerVersion.Parse("8.4.0-mysql");
}

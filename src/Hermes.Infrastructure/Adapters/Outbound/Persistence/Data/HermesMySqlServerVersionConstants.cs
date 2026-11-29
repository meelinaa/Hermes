using Microsoft.EntityFrameworkCore;

namespace Hermes.Infrastructure.Adapters.Outbound.Persistence.Data;

/// <summary>
/// Pomelo server-version tokens without probing the server during EF options registration (AutoDetect opens a TCP connection).
/// Used where an early handshake is undesirable (e.g. <c>Testing</c>, integration migrator).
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

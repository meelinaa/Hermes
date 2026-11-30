using Hermes.Infrastructure.Adapters.Outbound.Persistence.Data;
using Microsoft.EntityFrameworkCore;

namespace Hermes.UnitTests.TestHelpers;

/// <summary>
/// Creates the real database context for MySQL without a database. Any access to the database fails.
/// </summary>
internal static class UnconnectedDatabase
{
    public static HermesDbContext Create() =>
        new(new DbContextOptionsBuilder<HermesDbContext>()
            .UseMySql("Server=not-used", HermesMySqlServerVersionConstants.PinnedMysql84)
            .Options);
}

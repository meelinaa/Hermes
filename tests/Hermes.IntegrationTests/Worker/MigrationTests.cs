using Hermes.Infrastructure.Adapters.Outbound.Persistence.Data;
using Hermes.Infrastructure.Adapters.Outbound.Persistence.Repositories;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using MySqlConnector;

namespace Hermes.IntegrationTests.Worker;

/// <summary>
/// Tests the migrations with their own databases on MySQL. Only the containers of the worker tests allow this.
/// </summary>
[Trait("Integration", "Docker")]
[Collection(nameof(WorkerCollection))]
public sealed class MigrationTests(WorkerContainersFixture containers)
{
    /// <summary>
    /// Tests that each migration can be undone, e.g. to go back to an earlier version. Then all tables are exactly the same
    /// as before this migration. It can also be applied again.
    /// </summary>
    [Fact]
    public async Task Migrations_can_be_undone_and_applied_again()
    {
        // Arrange: all tables after each migration
        await using HermesDbContext db = CreateDatabase();
        IMigrator migrator = db.GetService<IMigrator>();
        string[] migrations = [Migration.InitialDatabase, .. db.Database.GetMigrations()];
        Dictionary<string, string> schemas = [];
        foreach (string migration in migrations)
        {
            await migrator.MigrateAsync(migration);
            schemas[migration] = await GetSchemaAsync(db);
        }

        // Act
        List<string> differences = [];
        foreach (string migration in migrations.Reverse().Skip(1))
        {
            await migrator.MigrateAsync(migration);
            string schema = await GetSchemaAsync(db);
            if (schema != schemas[migration])
                differences.Add($"Back to {migration}:\n{schema}\n\ninstead of\n{schemas[migration]}");
        }

        await migrator.MigrateAsync();

        // Assert
        Assert.True(differences.Count == 0, string.Join("\n\n", differences));
        Assert.Equal("", schemas[Migration.InitialDatabase]);
        Assert.Contains("CREATE TABLE `users`", schemas[migrations[^1]]);
        Assert.Equal(schemas[migrations[^1]], await GetSchemaAsync(db));
    }

    /// <summary>
    /// Tests that users can still sign in if their address was stored with capital letters (L39). Since then, the database
    /// distinguishes them, and Hermes always searches for small letters.
    /// </summary>
    [Fact]
    public async Task Stored_addresses_get_small_letters()
    {
        // Arrange
        await using HermesDbContext db = CreateDatabase();
        IMigrator migrator = db.GetService<IMigrator>();
        await migrator.MigrateAsync("PasswordVersions");
        await db.Database.ExecuteSqlAsync($"""
            INSERT INTO users (Name, Email, PasswordHash, IsEmailVerified, VerificationFailedAttempts, PasswordVersion)
            VALUES ('Erika', 'Info@MÜLLER.example', 'hash', 1, 0, 0)
            """);

        // Act
        await migrator.MigrateAsync();

        // Assert
        Assert.Equal("Erika", (await new UserRepository(db).GetUserByEmailAsync("info@müller.example"))?.Name);
    }

    private HermesDbContext CreateDatabase()
    {
        MySqlConnectionStringBuilder builder = new(containers.EmptyDatabaseConnectionString)
        {
            Database = $"migrations_{Guid.NewGuid():N}"
        };
        return new HermesDbContext(new DbContextOptionsBuilder<HermesDbContext>()
            .UseMySql(builder.ConnectionString, HermesMySqlServerVersionConstants.PinnedMysql84)
            .Options);
    }

    /// <summary>
    /// Returns the definitions of all tables without the one of EF Core.
    /// </summary>
    private static async Task<string> GetSchemaAsync(HermesDbContext db)
    {
        List<string> tables = await db.Database
            .SqlQuery<string>($"""
                SELECT TABLE_NAME AS Value FROM information_schema.TABLES
                WHERE TABLE_SCHEMA = DATABASE() AND TABLE_NAME <> '__EFMigrationsHistory'
                """)
            .ToListAsync();

        await db.Database.OpenConnectionAsync();
        List<string> definitions = [];
        foreach (string table in tables.Order(StringComparer.Ordinal))
        {
            await using MySqlCommand command = new($"SHOW CREATE TABLE `{table}`", (MySqlConnection)db.Database.GetDbConnection());
            await using MySqlDataReader reader = await command.ExecuteReaderAsync();
            Assert.True(await reader.ReadAsync());
            definitions.Add(reader.GetString(1));
        }

        await db.Database.CloseConnectionAsync();
        return string.Join("\n\n", definitions);
    }
}

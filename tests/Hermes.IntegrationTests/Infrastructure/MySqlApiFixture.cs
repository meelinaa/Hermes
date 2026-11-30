using MySqlConnector;
using Testcontainers.MySql;

namespace Hermes.IntegrationTests.Infrastructure;

/// <summary>MySQL + API factory; uses real TCP/SQL (not SQLite) so EF Core and DB health checks match production.</summary>
public sealed class MySqlApiFixture : IAsyncLifetime
{
    private MySqlContainer? _container;

    public HermesApiWebApplicationFactory Factory { get; private set; } = null!;

    public string ConnectionString => _container?.GetConnectionString()
        ?? throw new InvalidOperationException("Fixture not initialized; Ensure InitializeAsync completed.");

    public async Task InitializeAsync()
    {
        _container = new MySqlBuilder(MySqlTestImage.Name)
            .WithCleanUp(true)
            .Build();

        await _container.StartAsync().ConfigureAwait(false);

        await HermesDatabaseMigrationService.MigrateAsync(_container.GetConnectionString()).ConfigureAwait(false);

        Factory = new HermesApiWebApplicationFactory(_container.GetConnectionString());
        Factory.StartupFilters.Add(new ApiDescriptionCheck());
    }

    /// <summary>
    /// Marks a user's email address as verified directly in the database. Active subscriptions require this;
    /// tests for the verification flow itself must not use it.
    /// </summary>
    public async Task MarkEmailVerifiedAsync(int userId)
    {
        await using MySqlConnection connection = new(ConnectionString);
        await connection.OpenAsync().ConfigureAwait(false);
        await using MySqlCommand command = connection.CreateCommand();
        command.CommandText = "UPDATE users SET IsEmailVerified = 1 WHERE Id = @id";
        command.Parameters.AddWithValue("@id", userId);
        Assert.Equal(1, await command.ExecuteNonQueryAsync().ConfigureAwait(false));
    }

    public async Task DisposeAsync()
    {
        Factory?.Dispose();
        if (_container is not null)
            await _container.DisposeAsync().ConfigureAwait(false);
    }
}

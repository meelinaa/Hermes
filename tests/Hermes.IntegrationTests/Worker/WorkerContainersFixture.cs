using Hermes.IntegrationTests.Infrastructure;
using MySqlConnector;
using Testcontainers.MySql;
using Testcontainers.Redis;

namespace Hermes.IntegrationTests.Worker;

/// <summary>
/// The worker tests never run in parallel with other tests, because Hangfire keeps its storage and job activator in
/// static fields that all hosts in the process share.
/// </summary>
[CollectionDefinition(nameof(WorkerCollection), DisableParallelization = true)]
public sealed class WorkerCollection : ICollectionFixture<WorkerContainersFixture>
{
}

/// <summary>
/// MySQL, Redis, and MailHog for the worker tests. Each test uses its own database, so it never runs another test's jobs.
/// </summary>
public sealed class WorkerContainersFixture : IAsyncLifetime
{
    private readonly MySqlContainer _mySql = new MySqlBuilder(MySqlTestImage.Name)
        .WithUsername("root") // Needed to create a database for each test.
        .WithCleanUp(true)
        .Build();

    private readonly RedisContainer _redis = new RedisBuilder("redis:7-alpine")
        .WithCleanUp(true)
        .Build();

    public MailHogServer MailHog { get; } = new();

    public string RedisConnectionString => _redis.GetConnectionString();

    /// <summary>
    /// An empty database, for tests that do not use it.
    /// </summary>
    public string EmptyDatabaseConnectionString => _mySql.GetConnectionString();

    public Task InitializeAsync() => Task.WhenAll(_mySql.StartAsync(), _redis.StartAsync(), MailHog.StartAsync());

    public async Task DisposeAsync()
    {
        await MailHog.DisposeAsync();
        await _redis.DisposeAsync();
        await _mySql.DisposeAsync();
    }

    /// <summary>
    /// Creates a new database with all migrations.
    /// </summary>
    /// <returns>The connection string.</returns>
    public async Task<string> CreateDatabaseAsync()
    {
        MySqlConnectionStringBuilder builder = new(_mySql.GetConnectionString()) { Database = $"worker_{Guid.NewGuid():N}" };
        await HermesDatabaseMigrationService.MigrateAsync(builder.ConnectionString);
        return builder.ConnectionString;
    }
}

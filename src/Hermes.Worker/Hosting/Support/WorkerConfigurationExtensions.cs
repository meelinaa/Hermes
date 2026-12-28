namespace Hermes.Worker.Hosting.Support;

/// <summary>
/// Reads the addresses of the databases from the settings.
/// </summary>
internal static class WorkerConfigurationExtensions
{
    /// <summary>
    /// The database of Hermes. Without it, the worker cannot start.
    /// </summary>
    /// <param name="configuration">The settings of the worker.</param>
    /// <returns>The connection string.</returns>
    public static string GetDatabaseConnectionString(this IConfiguration configuration) =>
        configuration.GetConnectionString("DefaultConnection")
        ?? configuration["CONNECTION_STRING"]
        ?? throw new InvalidOperationException("Configure ConnectionStrings:DefaultConnection or CONNECTION_STRING.");

    /// <summary>
    /// The database for the jobs. It is the one of Hermes, unless the settings contain another one.
    /// </summary>
    /// <param name="configuration">The settings of the worker.</param>
    /// <returns>The connection string.</returns>
    public static string GetHangfireConnectionString(this IConfiguration configuration)
    {
        string? connectionString = configuration.GetConnectionString("Hangfire");
        return string.IsNullOrWhiteSpace(connectionString) ? configuration.GetDatabaseConnectionString() : connectionString;
    }

    /// <summary>
    /// Redis, which counts the requests of all workers. Without its address, the worker cannot start.
    /// </summary>
    /// <param name="configuration">The settings of the worker.</param>
    /// <returns>The connection string.</returns>
    public static string GetRedisConnectionString(this IConfiguration configuration)
    {
        string? connectionString = configuration.GetConnectionString("Redis");
        return string.IsNullOrWhiteSpace(connectionString)
            ? throw new InvalidOperationException("Configure ConnectionStrings:Redis.")
            : connectionString;
    }
}

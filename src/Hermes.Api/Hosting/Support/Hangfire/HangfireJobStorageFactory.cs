namespace Hermes.Api.Hosting.Support.Hangfire;

/// <summary>
/// Creates the storage for the jobs. The API and the worker use the same one.
/// </summary>
internal static class HangfireJobStorageFactory
{
    /// <summary>
    /// Creates the storage in MySQL.
    /// </summary>
    /// <param name="configuration">The settings of the API.</param>
    /// <returns>The storage.</returns>
    public static JobStorage Create(IConfiguration configuration)
    {
        // Most pages of the dashboard use variables in SQL, e.g. @rownum. Without this, they fail with an error.
        MySqlConnectionStringBuilder connection = new(configuration.GetHangfireConnectionString()) { AllowUserVariables = true };
        return new MySqlStorage(connection.ConnectionString, new MySqlStorageOptions { TablesPrefix = "Hangfire" });
    }
}

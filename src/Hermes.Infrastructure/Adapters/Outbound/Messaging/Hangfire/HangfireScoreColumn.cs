using MySqlConnector;

namespace Hermes.Infrastructure.Adapters.Outbound.Messaging.Hangfire;

/// <summary>
/// Corrects the column that says when recurring jobs and retries are due, in seconds since 1970. Hangfire.MySqlStorage 2.0.3
/// creates it as FLOAT, which rounds these times to 128 seconds. So jobs started late or were left out, and often, the
/// scheduler checked the same job again and again until it was due.
/// </summary>
/// <remarks>
/// New tables will be correct with the next version of the package, but it does not change existing ones:
/// https://github.com/arnoldasgudas/Hangfire.MySqlStorage/issues/31
/// </remarks>
public static class HangfireScoreColumn
{
    /// <summary>
    /// Changes the column to DOUBLE, which stores the times exactly. Does nothing if this has already happened.
    /// </summary>
    /// <param name="connectionString">The database with the tables of Hangfire, which must already exist.</param>
    public static void UseDouble(string connectionString)
    {
        using MySqlConnection connection = new(connectionString);
        connection.Open();
        using MySqlCommand command = connection.CreateCommand();
        command.CommandText = """
            SELECT DATA_TYPE FROM information_schema.COLUMNS
            WHERE TABLE_SCHEMA = DATABASE() AND TABLE_NAME = 'HangfireSet' AND COLUMN_NAME = 'Score'
            """;
        if (!string.Equals(command.ExecuteScalar()?.ToString(), "float", StringComparison.OrdinalIgnoreCase))
            return;

        // By default, MySQL would wait up to a year for other transactions that use the table.
        command.CommandText = "SET SESSION lock_wait_timeout = 30; ALTER TABLE HangfireSet MODIFY Score DOUBLE NOT NULL;";
        command.ExecuteNonQuery();
    }
}

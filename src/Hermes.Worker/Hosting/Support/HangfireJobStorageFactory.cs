namespace Hermes.Worker.Hosting.Support;

/// <summary>
/// Creates the storage for the jobs. The API and the worker use the same one.
/// </summary>
internal static class HangfireJobStorageFactory
{
    /// <summary>
    /// Creates the storage in MySQL, and its tables if they do not exist yet.
    /// </summary>
    /// <param name="configuration">The settings of the worker.</param>
    /// <returns>The storage.</returns>
    public static MySqlStorage Create(IConfiguration configuration)
    {
        string connectionString = configuration.GetHangfireConnectionString();
        MySqlStorage storage = new(connectionString, new MySqlStorageOptions
        {
            TablesPrefix = "Hangfire",

            // The storage does not tell the worker about new jobs, so each thread checks for them regularly. With the
            // default of 15 seconds, verification mails would often be late.
            QueuePollInterval = TimeSpan.FromSeconds(2),

            // If the worker crashes, its jobs start again this long after their start. With the default of 30 minutes, mails
            // would be very late. By then, the newsletter must no longer be reserved. Otherwise, its job would skip it, and
            // nothing else would send it. Sending a mail always ends earlier, so it never runs twice at the same time.
            // The library says that this option is obsolete because jobs start again immediately. They do not, and its
            // MySqlJobQueue still uses this value.
#pragma warning disable CS0618
            InvisibilityTimeout = NewsletterDigestLoggingDecorator.ActiveLeaseGracePeriod + TimeSpan.FromMinutes(1),
#pragma warning restore CS0618
        });
        HangfireScoreColumn.UseDouble(connectionString);
        return storage;
    }
}

namespace Hermes.Worker.Hosting;

/// <summary>
/// Lists everything that the worker installs, one line per topic. The code behind it is in
/// <see cref="Hermes.Worker.Hosting.DependencyInjection"/>.
/// </summary>
public static class WorkerServiceCollectionExtensions
{
    /// <summary>
    /// Adds all services of the worker. The tests also use this method, so they test the same worker.
    /// </summary>
    /// <param name="builder">The worker.</param>
    public static void AddHermesWorker(this HostApplicationBuilder builder)
    {
        // Use cases and what they need: database, security, mails, and news API
        builder.Services.AddHermesBackgroundUseCases();
        builder.Services.AddHermesWorkerOptions();
        builder.Services.AddHermesWorkerAdapters(builder.Configuration);
        builder.Services.AddHermesMailDelivery();

        // Runs the jobs, which call the use cases
        builder.Services.AddHermesHangfireServers(builder.Configuration);
    }
}

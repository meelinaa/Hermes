using System.Globalization;
using Hangfire;
using Hangfire.MySql;
using Hangfire.States;
using Hangfire.Storage;
using Hermes.Application.Ports.Inbound;
using Hermes.Domain.ValueObjects;
using Hermes.Infrastructure.Adapters.Outbound.External.NewsApi.Client;
using Hermes.IntegrationTests.Infrastructure;
using Hermes.Worker.Filters.Hangfire;
using Hermes.Worker.Hosting;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using MySqlConnector;
using StackExchange.Redis;

namespace Hermes.IntegrationTests.Worker;

/// <summary>
/// The real worker: the same services, Hangfire server, recurring jobs, and appsettings.json as in production. Tests only
/// set connections, keys, and timeouts, and replace the network access of the news API client.
/// </summary>
internal sealed class WorkerTestHost : IAsyncDisposable
{
    private static readonly string[] _queues = [EnqueuedState.DefaultQueue, NewsletterQueueFilter.QUEUE_NAME];

    private readonly IHost _host;
    private readonly JobStorage _storage;
    private readonly IMonitoringApi _monitoring;

    private WorkerTestHost(IHost host, string connectionString)
    {
        _host = host;

        // Creating another host changes Hangfire's static fields, so this host reads them right away.
        _storage = host.Services.GetRequiredService<JobStorage>();
        _ = host.Services.GetRequiredService<JobActivator>();

        // Hangfire's job lists need user variables. The worker does not, so it keeps its production connection settings.
        MySqlConnectionStringBuilder builder = new(connectionString) { AllowUserVariables = true };
        _monitoring = new MySqlStorage(builder.ConnectionString, new MySqlStorageOptions { TablesPrefix = "Hangfire" }).GetMonitoringApi();
    }

    /// <summary>
    /// Creates a worker that has not been started.
    /// </summary>
    public static WorkerTestHost Create(
        string connectionString,
        WorkerContainersFixture containers,
        HttpMessageHandler newsApi,
        bool demoMode = false,
        params (string Name, string? Value)[] settings) =>
        new(CreateBuilder(connectionString, containers, newsApi, demoMode, settings).Build(), connectionString);

    /// <summary>
    /// Adds the worker's services and settings. In demo mode, there is no API key.
    /// </summary>
    /// <param name="settings">Settings that this test changes.</param>
    public static HostApplicationBuilder CreateBuilder(
        string connectionString,
        WorkerContainersFixture containers,
        HttpMessageHandler newsApi,
        bool demoMode = false,
        params (string Name, string? Value)[] settings)
    {
        HostApplicationBuilder builder = new(new HostApplicationBuilderSettings { DisableDefaults = true, EnvironmentName = "Testing" });
        builder.Configuration
            .AddJsonFile(Path.Combine(AppContext.BaseDirectory, "worker.appsettings.json"), optional: false)
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:DefaultConnection"] = connectionString,
                ["ConnectionStrings:Redis"] = containers.RedisConnectionString,
                ["Email:Host"] = containers.MailHog.Host,
                ["Email:Port"] = containers.MailHog.SmtpPort.ToString(CultureInfo.InvariantCulture),
                ["Unsubscribe:SigningKey"] = IntegrationTestAuthOptions.UNSUBSCRIBE_SIGNING_KEY,
                ["NewsApi:Key"] = demoMode ? "" : "test-key",
                ["NewsApi:DemoMode"] = demoMode.ToString(),

                // Long enough for answers that a test holds back.
                ["HttpResilience:AttemptTimeoutSeconds"] = "60",
                ["HttpResilience:TotalRequestTimeoutSeconds"] = "120",
                ["HttpResilience:CircuitBreakerSamplingDurationSeconds"] = "120",
            })
            .AddInMemoryCollection(settings.Select(setting => KeyValuePair.Create(setting.Name, setting.Value)));

        builder.AddHermesWorker();
        builder.Services.AddHttpClient(nameof(NewsApiClient)).ConfigurePrimaryHttpMessageHandler(() => newsApi);
        return builder;
    }

    /// <summary>
    /// Starts the worker like Program.cs does.
    /// </summary>
    public async Task StartAsync()
    {
        AddRecurringJobs();
        await _host.StartAsync();
    }

    /// <summary>
    /// Adds the recurring jobs like Program.cs does, without starting the worker.
    /// </summary>
    public void AddRecurringJobs() => _host.AddHermesRecurringJobs();

    /// <summary>
    /// Adds the newsletter scheduler with another ID, like an older version of the worker.
    /// </summary>
    public void AddFormerScheduler(string id) =>
        _host.Services.GetRequiredService<IRecurringJobManager>()
            .AddOrUpdate<INewsletterSchedulerRunner>(id, scheduler => scheduler.RunAsync(CancellationToken.None), Cron.Minutely());

    public Task StopAsync() => _host.StopAsync();

    public async ValueTask DisposeAsync()
    {
        await StopAsync();
        await _host.Services.GetRequiredService<IConnectionMultiplexer>().DisposeAsync();
        _host.Dispose();
    }

    /// <summary>
    /// Runs the newsletter scheduler once, even if the worker has not been started.
    /// </summary>
    public async Task RunSchedulerAsync()
    {
        await using AsyncServiceScope scope = _host.Services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<INewsletterSchedulerRunner>().RunAsync();
    }

    /// <summary>
    /// Returns how many workers are running. Each of them has two Hangfire servers, but only one for the default queue.
    /// </summary>
    public int GetWorkerCount() => _monitoring.Servers().Count(server => server.Queues.Contains(EnqueuedState.DefaultQueue));

    /// <summary>
    /// Returns how many threads process this queue.
    /// </summary>
    public int GetThreadCount(string queue) =>
        _monitoring.Servers().Where(server => server.Queues.Contains(queue)).Sum(server => server.WorkersCount);

    public IStorageConnection OpenStorage() => _storage.GetConnection();

    public List<RecurringJobDto> GetRecurringJobs()
    {
        using IStorageConnection connection = _storage.GetConnection();
        return connection.GetRecurringJobs();
    }

    public void TriggerRecurringJob(string id) => _host.Services.GetRequiredService<IRecurringJobManager>().Trigger(id);

    /// <summary>
    /// Returns the IDs of waiting jobs that call the given method for this user.
    /// </summary>
    public List<string> GetQueuedJobs(string methodName, UserId userId) =>
        [.. _queues.SelectMany(queue => _monitoring.EnqueuedJobs(queue, 0, 1000))
            .Where(job => job.Value.Job?.Method.Name == methodName && userId.Equals(job.Value.Job.Args[0]))
            .Select(job => job.Key)];

    public long GetQueuedJobCount() => _queues.Sum(_monitoring.EnqueuedCount);

    /// <summary>
    /// Returns the queues into which a job has been put, starting with the latest one.
    /// </summary>
    public string[] GetQueueHistory(string jobId) =>
        [.. _monitoring.JobDetails(jobId).History
            .Where(state => state.StateName == EnqueuedState.StateName)
            .Select(state => state.Data["Queue"])];

    public string? GetJobState(string jobId)
    {
        using IStorageConnection connection = _storage.GetConnection();
        return connection.GetStateData(jobId)?.Name;
    }

    /// <summary>
    /// Returns why a job failed, or an empty text if it did not.
    /// </summary>
    public string GetFailureReason(string jobId)
    {
        using IStorageConnection connection = _storage.GetConnection();
        StateData state = connection.GetStateData(jobId);
        if (state.Name == SucceededState.StateName)
            return string.Empty;

        state.Data.TryGetValue("ExceptionMessage", out string? message);
        return $"{state.Reason} {message}";
    }

    /// <summary>
    /// Starts a job right away that would otherwise wait for its next attempt.
    /// </summary>
    public void Requeue(string jobId) =>
        Assert.True(_host.Services.GetRequiredService<IBackgroundJobClient>().Requeue(jobId));

    public void DeleteJob(string jobId) =>
        Assert.True(_host.Services.GetRequiredService<IBackgroundJobClient>().Delete(jobId));

    /// <summary>
    /// Describes failed and repeated jobs to explain a timeout.
    /// </summary>
    public string DescribeErrors()
    {
        using IStorageConnection connection = _storage.GetConnection();
        string[] errors =
        [
            .. _monitoring.FailedJobs(0, 10).Select(job => $"{job.Value.Job}: {job.Value.ExceptionMessage}"),
            .. _monitoring.ScheduledJobs(0, 10).Select(job => $"{job.Value.Job}: {connection.GetStateData(job.Key)?.Reason}"),
        ];
        return errors.Length == 0 ? "No job has failed." : string.Join(Environment.NewLine, errors);
    }
}

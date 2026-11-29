using System.Globalization;
using Hangfire;
using Hangfire.MySql;
using Hangfire.Storage;
using Hermes.Application.Ports.Inbound;
using Hermes.Domain.ValueObjects;
using Hermes.Infrastructure.Adapters.Outbound.External.NewsApi.Client;
using Hermes.IntegrationTests.Infrastructure;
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
    /// Creates a worker that has not been started. In demo mode, it has no API key.
    /// </summary>
    public static WorkerTestHost Create(
        string connectionString,
        WorkerContainersFixture containers,
        HttpMessageHandler newsApi,
        bool demoMode,
        string unsubscribeSigningKey = IntegrationTestAuthOptions.UNSUBSCRIBE_SIGNING_KEY)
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
                ["Unsubscribe:SigningKey"] = unsubscribeSigningKey,
                ["NewsApi:Key"] = demoMode ? "" : "test-key",
                ["NewsApi:DemoMode"] = demoMode.ToString(),

                // Long enough for answers that a test holds back.
                ["HttpResilience:AttemptTimeoutSeconds"] = "60",
                ["HttpResilience:TotalRequestTimeoutSeconds"] = "120",
                ["HttpResilience:CircuitBreakerSamplingDurationSeconds"] = "120",
            });

        builder.AddHermesWorker();
        builder.Services.AddHttpClient(nameof(NewsApiClient)).ConfigurePrimaryHttpMessageHandler(() => newsApi);
        return new WorkerTestHost(builder.Build(), connectionString);
    }

    /// <summary>
    /// Starts the worker like Program.cs does.
    /// </summary>
    public async Task StartAsync()
    {
        _host.AddHermesRecurringJobs();
        await _host.StartAsync();
    }

    public async ValueTask DisposeAsync()
    {
        await _host.StopAsync();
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

    public int GetServerCount() => _monitoring.Servers().Count;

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
        [.. _monitoring.EnqueuedJobs("default", 0, 1000)
            .Where(job => job.Value.Job?.Method.Name == methodName && userId.Equals(job.Value.Job.Args[0]))
            .Select(job => job.Key)];

    public string? GetJobState(string jobId)
    {
        using IStorageConnection connection = _storage.GetConnection();
        return connection.GetStateData(jobId)?.Name;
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

using System.Collections.Concurrent;
using System.Diagnostics;
using Hermes.Infrastructure;
using Hermes.Infrastructure.Adapters.Outbound.Persistence.Data;
using Hermes.IntegrationTests.Infrastructure;
using Hermes.Worker.Hosting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using OpenTelemetry;
using OpenTelemetry.Exporter;
using OpenTelemetry.Trace;

namespace Hermes.IntegrationTests.Worker;

/// <summary>
/// Tests what the worker records for OpenTelemetry. Nobody receives it in these tests, so they do not wait long for this.
/// </summary>
[Trait("Integration", "Docker")]
[Collection(nameof(HermesIntegrationCollection))]
public sealed class WorkerTelemetryTests(MySqlApiFixture fixture)
{
    /// <summary>
    /// Tests that traces contain the database queries. There is no stable version of the package for this, so an update of
    /// EF Core could turn it off without anyone noticing.
    /// </summary>
    [Fact]
    public async Task Traces_contain_database_queries()
    {
        // Act
        IEnumerable<Activity> activities = await RecordAsync(
            services => services.GetRequiredService<HermesDbContext>().Users.AnyAsync());

        // Assert
        Assert.Contains(activities, activity => activity.Source.Name.Contains("EntityFrameworkCore", StringComparison.Ordinal));
    }

    /// <summary>
    /// Tests that traces contain requests to other services, e.g. to the news API. They must not contain what users search
    /// for or the key, which is sent in a header.
    /// </summary>
    [Fact]
    public async Task Traces_contain_requests_but_no_search_terms_or_keys()
    {
        // Arrange
        using HttpClient client = new();
        client.DefaultRequestHeaders.Add("X-Api-Key", "secret-key");

        // Act
        IEnumerable<Activity> activities = await RecordAsync(_ => Assert.ThrowsAsync<HttpRequestException>(
            () => client.GetAsync("http://127.0.0.1:9/v2/everything?q=secret-search")));

        // Assert
        Activity request = Assert.Single(activities, activity => activity.Source.Name == "System.Net.Http");
        Assert.Equal("http://127.0.0.1:9/v2/everything?*", request.GetTagItem("url.full"));
        Assert.DoesNotContain(request.TagObjects, tag => tag.Value?.ToString()?.Contains("secret") == true);
    }

    /// <summary>
    /// Runs an action with the settings of the worker.
    /// </summary>
    /// <returns>Everything that belongs to the action. Other tests may be recorded at the same time.</returns>
    private async Task<IEnumerable<Activity>> RecordAsync(Func<IServiceProvider, Task> action)
    {
        HostApplicationBuilder builder = new(new HostApplicationBuilderSettings { DisableDefaults = true });
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["OpenTelemetry:Enabled"] = "true",
            ["OpenTelemetry:OtlpEndpoint"] = "http://127.0.0.1:9",
        });
        builder.AddHermesWorkerOpenTelemetry();
        ActivityCollector collector = new();
        builder.Services.PostConfigure<OtlpExporterOptions>(options => options.TimeoutMilliseconds = 100);
        builder.Services.ConfigureOpenTelemetryTracerProvider(tracing => tracing.AddProcessor(collector));
        builder.Services.AddSingleton(TimeProvider.System);
        builder.Services.AddHermesPersistence(fixture.ConnectionString);
        using IHost host = builder.Build();
        await host.StartAsync();

        using ActivitySource source = new("Hermes.Worker");
        ActivityTraceId traceId;
        using (Activity job = source.StartActivity("job")!)
        using (IServiceScope scope = host.Services.CreateScope())
        {
            traceId = job.TraceId;
            await action(scope.ServiceProvider);
        }

        await host.StopAsync();
        return collector.Activities.Where(activity => activity.TraceId == traceId);
    }

    private sealed class ActivityCollector : BaseProcessor<Activity>
    {
        public ConcurrentQueue<Activity> Activities { get; } = new();

        public override void OnEnd(Activity data) => Activities.Enqueue(data);
    }
}

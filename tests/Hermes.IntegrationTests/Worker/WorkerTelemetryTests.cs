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
using OpenTelemetry.Trace;

namespace Hermes.IntegrationTests.Worker;

/// <summary>
/// Tests what the worker records for OpenTelemetry. Nobody receives it in these tests.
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
        // Arrange
        HostApplicationBuilder builder = new(new HostApplicationBuilderSettings { DisableDefaults = true });
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["OpenTelemetry:Enabled"] = "true",
            ["OpenTelemetry:OtlpEndpoint"] = "http://127.0.0.1:9",
        });
        builder.AddHermesWorkerOpenTelemetry();
        ActivityCollector collector = new();
        builder.Services.ConfigureOpenTelemetryTracerProvider(tracing => tracing.AddProcessor(collector));
        builder.Services.AddSingleton(TimeProvider.System);
        builder.Services.AddHermesPersistence(fixture.ConnectionString, HermesMySqlServerVersionConstants.PinnedMysql84);
        using IHost host = builder.Build();
        await host.StartAsync();

        // Act: other tests may also use the database, so this query belongs to its own trace
        using ActivitySource source = new("Hermes.Worker");
        ActivityTraceId traceId;
        using (Activity job = source.StartActivity("job")!)
        using (IServiceScope scope = host.Services.CreateScope())
        {
            traceId = job.TraceId;
            await scope.ServiceProvider.GetRequiredService<HermesDbContext>().Users.AnyAsync();
        }

        await host.StopAsync();

        // Assert
        Assert.Contains(
            collector.Activities,
            activity => activity.TraceId == traceId && activity.Source.Name.Contains("EntityFrameworkCore", StringComparison.Ordinal));
    }

    private sealed class ActivityCollector : BaseProcessor<Activity>
    {
        public ConcurrentQueue<Activity> Activities { get; } = new();

        public override void OnEnd(Activity data) => Activities.Enqueue(data);
    }
}

using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.RegularExpressions;
using DotNet.Testcontainers.Builders;
using DotNet.Testcontainers.Containers;
using Hermes.Api;
using Hermes.Application.Observability;
using Hermes.IntegrationTests.Infrastructure;
using Hermes.Worker.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using OpenTelemetry.Exporter;
using OpenTelemetry.Metrics;
using Xunit.Abstractions;

namespace Hermes.IntegrationTests.Monitoring;

/// <summary>
/// The API and the worker send their metrics to a real Prometheus, with the settings of deploy/docker. The alerts and the
/// dashboard only work if each metric they use arrives with this name. Renaming a metric in the code, or an update of
/// OpenTelemetry or Prometheus that changes a name, would turn them off without any error.
/// </summary>
[Trait("Integration", "Docker")]
[Collection(nameof(HermesIntegrationCollection))]
public sealed partial class PrometheusMonitoringTests(MySqlApiFixture fixture, ITestOutputHelper output) : IAsyncLifetime
{
    private const int PORT = 9090;

    private static readonly string MonitoringFolder = Path.Combine(FindMainFolder(), "deploy", "docker", "monitoring");

    private static readonly (string Image, string[] Command) PrometheusService = ReadPrometheusService();

    private readonly IContainer _prometheus = new ContainerBuilder(PrometheusService.Image)
        .WithResourceMapping(FilePath.Of(Path.Combine(MonitoringFolder, "prometheus.yml")), DirectoryPath.Of("/etc/prometheus/"))
        .WithResourceMapping(FilePath.Of(Path.Combine(MonitoringFolder, "alerts.yml")), DirectoryPath.Of("/etc/prometheus/"))
        .WithCommand(PrometheusService.Command)
        .WithPortBinding(PORT, assignRandomHostPort: true)
        .WithWaitStrategy(Wait.ForUnixContainer().UntilHttpRequestIsSucceeded(request => request.ForPort(PORT).ForPath("/-/ready")))
        .WithCleanUp(true)
        .Build();

    private Uri PrometheusAddress => new($"http://{_prometheus.Hostname}:{_prometheus.GetMappedPublicPort(PORT)}/");

    private string MetricsEndpoint => new Uri(PrometheusAddress, "/api/v1/otlp/v1/metrics").ToString();

    public Task InitializeAsync() => _prometheus.StartAsync();

    public async Task DisposeAsync() => await _prometheus.DisposeAsync();

    /// <summary>
    /// After the API answered requests and the worker sent a newsletter and a mail, Prometheus knows every metric that
    /// the alerts and the dashboard use. Every query of the dashboard is valid.
    /// </summary>
    [Fact]
    public async Task Alerts_and_dashboard_only_use_metrics_that_Hermes_sends()
    {
        // Act
        await SendWorkerMetricsAsync();
        await SendApiMetricsAsync();

        // Assert
        HashSet<string> received = await GetMetricNamesAsync();
        output.WriteLine(string.Join(Environment.NewLine, received.Order(StringComparer.Ordinal)));
        string[] queries = [.. ReadAlertQueries(), .. ReadDashboardQueries()];
        string[] used = [.. queries.SelectMany(query => MetricName().Matches(query).Select(match => match.Value)).Distinct()];
        Assert.Contains("hermes_newsletters_total", used);
        Assert.Contains("http_server_request_duration_seconds_count", used);
        Assert.All(used, name => Assert.Contains(name, received));
        foreach (string query in queries)
        {
            JsonElement result = await QueryAsync(query.Replace("$__rate_interval", "5m", StringComparison.Ordinal));
            Assert.True(result.GetProperty("status").GetString() == "success", $"{query}: {result}");
        }
    }

    /// <summary>
    /// The counters report each result with 0 from the start, so an alert also finds the first failure. The service is a
    /// label of each value.
    /// </summary>
    [Fact]
    public async Task Counters_report_each_result_from_the_start()
    {
        // Act
        await SendWorkerMetricsAsync();

        // Assert
        JsonElement result = await QueryAsync("hermes_newsletters_total{service_name=\"Hermes.Worker\"}");
        string[] results = [.. result.GetProperty("data").GetProperty("result").EnumerateArray()
            .Select(series => series.GetProperty("metric").GetProperty("result").GetString()!)
            .Order(StringComparer.Ordinal)];
        Assert.Equal(["failed", "sent", "skipped"], results);
        JsonElement mails = await QueryAsync("count(hermes_mails_total{service_name=\"Hermes.Worker\"})");
        Assert.Equal("6", mails.GetProperty("data").GetProperty("result")[0].GetProperty("value")[1].GetString());
    }

    /// <summary>
    /// A newsletter that fails before the first export still counts as an increase. Prometheus adds a 0 at the start of
    /// the series, which OpenTelemetry sends with each value. Otherwise, the series would start with 1, and the alert
    /// would miss this failure. The same would happen with the newsletters that a restarted worker finds missed in its
    /// first run.
    /// </summary>
    [Fact]
    public async Task First_value_of_a_new_series_counts_as_increase()
    {
        // Act: the first export happens after the failure.
        await SendWorkerMetricsAsync(beforeExport: () => HermesMetrics.Shared.RecordNewsletter(HermesMetrics.FAILED, TimeSpan.FromSeconds(1)));

        // Assert
        JsonElement increase = await QueryAsync("sum(increase(hermes_newsletters_total{result=\"failed\"}[5m]))");
        JsonElement[] result = [.. increase.GetProperty("data").GetProperty("result").EnumerateArray()];
        Assert.True(result.Length == 1, increase.ToString());
        Assert.True(double.Parse(result[0].GetProperty("value")[1].GetString()!, CultureInfo.InvariantCulture) >= 1, increase.ToString());
    }

    /// <summary>
    /// Sends the metrics of the worker once: it records a newsletter, a mail, and a run of the scheduler, and asks
    /// Prometheus whether it is ready, so the requests of the worker are measured as well.
    /// </summary>
    /// <param name="beforeExport">Records more before the export.</param>
    private async Task SendWorkerMetricsAsync(Action? beforeExport = null)
    {
        HostApplicationBuilder builder = new(new HostApplicationBuilderSettings { DisableDefaults = true });
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["OpenTelemetry:Enabled"] = "true",
            ["OpenTelemetry:OtlpEndpoint"] = "http://127.0.0.1:9",
            ["OpenTelemetry:MetricsEndpoint"] = MetricsEndpoint,
        });
        builder.AddHermesWorkerOpenTelemetry();
        builder.Services.AddHttpClient();
        using IHost host = builder.Build();
        await host.StartAsync();

        HermesMetrics.Shared.RecordNewsletter(HermesMetrics.SENT, TimeSpan.FromSeconds(1.5));
        HermesMetrics.Shared.RecordMail(HermesMetrics.VERIFICATION_MAIL, HermesMetrics.SENT);
        HermesMetrics.Shared.RecordSchedulerRun(queued: 1, missed: 0);
        beforeExport?.Invoke();
        using (HttpClient client = host.Services.GetRequiredService<IHttpClientFactory>().CreateClient())
        using (HttpResponseMessage ready = await client.GetAsync(new Uri(PrometheusAddress, "/-/ready")))
            ready.EnsureSuccessStatusCode();

        Assert.True(host.Services.GetRequiredService<MeterProvider>().ForceFlush(10_000));
        await host.StopAsync();
    }

    /// <summary>
    /// Sends the metrics of the API once, after a successful request and one that does not find anything.
    /// </summary>
    private async Task SendApiMetricsAsync()
    {
        await using WebApplicationFactory<ApiWebApplicationMarker> api = fixture.Factory.WithWebHostBuilder(builder =>
        {
            builder.UseSetting("OpenTelemetry:Enabled", "true");
            builder.UseSetting("OpenTelemetry:OtlpEndpoint", "http://127.0.0.1:9");
            builder.UseSetting("OpenTelemetry:MetricsEndpoint", MetricsEndpoint);
            builder.ConfigureTestServices(services => services.PostConfigure<OtlpExporterOptions>(options => options.TimeoutMilliseconds = 10_000));
        });
        using HttpClient client = api.CreateClient();
        using (HttpResponseMessage health = await client.GetAsync("/health/live"))
            health.EnsureSuccessStatusCode();
        using (HttpResponseMessage missing = await client.GetAsync("/api/v1/does-not-exist"))
            Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);

        Assert.True(api.Services.GetRequiredService<MeterProvider>().ForceFlush(10_000));
    }

    private async Task<HashSet<string>> GetMetricNamesAsync()
    {
        using HttpClient prometheus = new() { BaseAddress = PrometheusAddress };
        using JsonDocument names = (await prometheus.GetFromJsonAsync<JsonDocument>("/api/v1/label/__name__/values"))!;
        return [.. names.RootElement.GetProperty("data").EnumerateArray().Select(name => name.GetString()!)];
    }

    private async Task<JsonElement> QueryAsync(string query)
    {
        using HttpClient prometheus = new() { BaseAddress = PrometheusAddress };
        using HttpResponseMessage response = await prometheus.PostAsync(
            "/api/v1/query", new FormUrlEncodedContent([new KeyValuePair<string, string>("query", query)]));
        return await response.Content.ReadFromJsonAsync<JsonElement>();
    }

    /// <summary>The queries of all alerts, without their texts.</summary>
    private static IEnumerable<string> ReadAlertQueries() =>
        AlertQuery().Matches(File.ReadAllText(Path.Combine(MonitoringFolder, "alerts.yml")).ReplaceLineEndings("\n"))
            .Select(match => match.Groups["inline"].Success ? match.Groups["inline"].Value : match.Groups["block"].Value);

    /// <summary>The queries of all panels of all dashboards.</summary>
    private static IEnumerable<string> ReadDashboardQueries() =>
        Directory.EnumerateFiles(Path.Combine(MonitoringFolder, "grafana", "dashboards"), "*.json")
            .SelectMany(file => FindQueries(JsonDocument.Parse(File.ReadAllText(file)).RootElement));

    private static IEnumerable<string> FindQueries(JsonElement element) => element.ValueKind switch
    {
        JsonValueKind.Object => element.EnumerateObject().SelectMany(property =>
            property.Name == "expr" ? [property.Value.GetString()!] : FindQueries(property.Value)),
        JsonValueKind.Array => element.EnumerateArray().SelectMany(FindQueries),
        _ => [],
    };

    /// <summary>The image and the options that docker-compose.yml uses, so the test checks the same Prometheus.</summary>
    private static (string Image, string[] Command) ReadPrometheusService()
    {
        string compose = File.ReadAllText(Path.Combine(FindMainFolder(), "deploy", "docker", "docker-compose.yml")).ReplaceLineEndings("\n");
        Match service = PrometheusInCompose().Match(compose);
        return service.Success
            ? (service.Groups["image"].Value, [.. service.Groups["option"].Captures.Select(option => option.Value)])
            : throw new InvalidOperationException("docker-compose.yml has no Prometheus with options.");
    }

    private static string FindMainFolder()
    {
        for (DirectoryInfo? directory = new(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            if (File.Exists(Path.Combine(directory.FullName, "Hermes.sln")))
                return directory.FullName;
        }

        throw new DirectoryNotFoundException($"No folder with Hermes.sln above {AppContext.BaseDirectory}.");
    }

    [GeneratedRegex(@"^  hermes-prometheus:\n    image: (?<image>\S+)\n(?:    (?!command:).*\n)*    command:\n(?:(?:      - (?<option>\S+)|      #.*)\n)+", RegexOptions.Multiline)]
    private static partial Regex PrometheusInCompose();

    [GeneratedRegex(@"\b(?:hermes|http_server|http_client|dotnet|process|aspnetcore|kestrel)_[a-z_]+\b")]
    private static partial Regex MetricName();

    [GeneratedRegex(@"^ +expr: (?:\|\n(?<block>(?: {10}.*\n)+)|(?<inline>.+)\n)", RegexOptions.Multiline)]
    private static partial Regex AlertQuery();
}

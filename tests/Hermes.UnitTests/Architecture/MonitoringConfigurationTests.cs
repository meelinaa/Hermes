using System.Text.Json;
using System.Text.RegularExpressions;
using Hermes.UnitTests.TestHelpers;
using Xunit;

namespace Hermes.UnitTests.Architecture;

/// <summary>
/// Verifies that the files of the monitoring in deploy/docker/monitoring fit together. The integration tests check that
/// every metric they use arrives in Prometheus.
/// </summary>
public sealed partial class MonitoringConfigurationTests
{
    private const string FOLDER = "deploy/docker/monitoring";

    /// <summary>
    /// Tests that each alert has a test with made-up values, which fires it, and that the CI runs these tests. Each alert
    /// says how bad it is and what to check.
    /// </summary>
    [Fact]
    public void Each_alert_Should_BeTested()
    {
        string alerts = RepositoryFiles.Read(FOLDER, "alerts.yml");
        string tests = RepositoryFiles.Read(FOLDER, "alerts.test.yml");
        string[] names = [.. AlertName().Matches(alerts).Select(match => match.Groups[1].Value)];

        Assert.Equal(7, names.Length);
        Assert.All(names, name => Assert.Matches($@"alertname: {name}\n\s+exp_alerts:\n\s+- exp_labels:", tests));
        Assert.Equal(names.Length, Regex.Matches(alerts, @"\n {10}severity: (critical|warning)\n").Count);
        Assert.Equal(names.Length, Regex.Matches(alerts, @"\n {10}summary: .+\n {10}description: .+\n").Count);
        Assert.Contains("test rules alerts.test.yml", RepositoryFiles.Read(".github", "workflows", "ci-cd.yml"));
    }

    /// <summary>
    /// Tests that the dashboard reads from the data source that Grafana creates, and that Grafana opens it as its home
    /// page. Each panel explains what it shows.
    /// </summary>
    [Fact]
    public void Dashboard_Should_UseProvisionedDataSource()
    {
        string dataSource = RepositoryFiles.Read(FOLDER, "grafana", "provisioning", "datasources", "prometheus.yml");
        string uid = Regex.Match(dataSource, @"\n    uid: (\S+)\n").Groups[1].Value;
        using JsonDocument dashboard = JsonDocument.Parse(RepositoryFiles.Read(FOLDER, "grafana", "dashboards", "hermes.json"));
        JsonElement[] panels = [.. dashboard.RootElement.GetProperty("panels").EnumerateArray().Where(panel => panel.GetProperty("type").GetString() != "row")];

        Assert.Equal("hermes-prometheus", uid);
        Assert.NotEmpty(panels);
        Assert.All(panels, panel =>
        {
            Assert.Equal(uid, panel.GetProperty("datasource").GetProperty("uid").GetString());
            Assert.All(panel.GetProperty("targets").EnumerateArray(), target => Assert.Equal(uid, target.GetProperty("datasource").GetProperty("uid").GetString()));
            Assert.False(string.IsNullOrWhiteSpace(panel.GetProperty("description").GetString()), panel.GetProperty("title").GetString());
        });
        Assert.Contains(
            "\n      - GF_DASHBOARDS_DEFAULT_HOME_DASHBOARD_PATH=/etc/grafana/dashboards/hermes.json\n",
            RepositoryFiles.Read("deploy", "docker", "docker-compose.yml"));
    }

    /// <summary>
    /// Tests that Alertmanager sends the alerts to MailHog in the Docker network, so they can be seen at once, and also
    /// says when an alert is over.
    /// </summary>
    [Fact]
    public void Alerts_Should_ArriveAsMails()
    {
        string alertmanager = RepositoryFiles.Read(FOLDER, "alertmanager.yml");

        Assert.Contains("\n  smtp_smarthost: hermes-mailhog:1025\n", alertmanager);
        Assert.Contains("\n        send_resolved: true\n", alertmanager);
        Assert.Contains("\n        - targets: [\"hermes-alertmanager:9093\"]\n", RepositoryFiles.Read(FOLDER, "prometheus.yml"));
    }

    [GeneratedRegex(@"^      - alert: (\w+)$", RegexOptions.Multiline)]
    private static partial Regex AlertName();
}

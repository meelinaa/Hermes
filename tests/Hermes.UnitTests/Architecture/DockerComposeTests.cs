using System.Text.RegularExpressions;
using Hermes.Infrastructure.Adapters.Outbound.Persistence.Data;
using Hermes.UnitTests.TestHelpers;
using Xunit;

namespace Hermes.UnitTests.Architecture;

/// <summary>
/// Verifies the parts of the Docker Compose files that must not change by accident.
/// </summary>
public sealed class DockerComposeTests
{
    /// <summary>
    /// Tests that both Compose files use the MySQL version that the code is built for. The integration tests get their
    /// image from the same version, so queries run on the version they were tested with.
    /// </summary>
    [Theory]
    [InlineData("docker-compose.yml")]
    [InlineData("docker-compose.infra.yml")]
    public void MySqlImage_Should_MatchPinnedVersion(string fileName)
    {
        IEnumerable<string> images = Regex.Matches(ReadComposeFile(fileName), @"^\s+image:\s*(mysql\S*)", RegexOptions.Multiline)
            .Select(match => match.Groups[1].Value);

        Assert.Equal([$"mysql:{HermesMySqlServerVersionConstants.PinnedMysql84.Version.ToString(2)}"], images);
    }

    /// <summary>
    /// Tests that each Compose file sets its own project name. Without one, Compose uses the folder name "docker", and
    /// "--remove-orphans" deletes the containers of other projects with that name.
    /// The volume names must stay the same. With a new name, MySQL would start with an empty database.
    /// </summary>
    [Theory]
    [InlineData("docker-compose.yml", "hermes", "docker_hermes_data")]
    [InlineData("docker-compose.infra.yml", "hermes-dev", "hermes_data")]
    public void ComposeFile_Should_HaveOwnProjectName_AndKeepVolumeName(string fileName, string projectName, string volumeName)
    {
        string compose = ReadComposeFile(fileName);

        Assert.Equal(projectName, Regex.Match(compose, @"^name:\s*(\S+)", RegexOptions.Multiline).Groups[1].Value);
        Assert.Equal(
            volumeName,
            Regex.Match(compose, @"^volumes:\s*\n\s+hermes_data:\s*\n(?:\s+#.*\n)*\s+name:\s*(\S+)", RegexOptions.Multiline).Groups[1].Value);
    }

    /// <summary>
    /// Tests that the API and the worker get the same news settings. Without a key, live searches or newsletters would fail.
    /// If only one of them used demo mode, users would see a mix of made-up and real news. Demo mode must be off by default.
    /// Keys from an older .env file (NEWS_DATA_IO_KEY) must still work.
    /// </summary>
    [Fact]
    public void ApiAndWorker_Should_GetSameNewsSettings()
    {
        string compose = ReadComposeFile("docker-compose.yml");

        foreach (string service in new[] { "hermes-api", "hermes-worker" })
        {
            string settings = Regex.Match(compose, $@"^  {service}:\n(?:(?:    .*)?\n)+", RegexOptions.Multiline).Value;
            Assert.Contains("- NewsApi__Key=${NEWS_API_KEY:-${NEWS_DATA_IO_KEY:-}}\n", settings);
            Assert.Contains("- NewsApi__DemoMode=${NEWS_DEMO_MODE:-false}\n", settings);
        }

        Assert.Contains("\nNEWS_DEMO_MODE=false\n", ReadComposeFile(".env.example"));
    }

    /// <summary>
    /// Tests that Compose does not start without the secrets, and that the template does not contain usable ones (M18).
    /// Otherwise, setups would share secrets that anyone can read in this repository.
    /// </summary>
    [Theory]
    [InlineData("MYSQL_ROOT_PASSWORD")]
    [InlineData("MYSQL_PASSWORD")]
    [InlineData("JWT_SIGNING_KEY")]
    [InlineData("UNSUBSCRIBE_SIGNING_KEY")]
    public void Secrets_Should_BeRequired(string name)
    {
        // "$${" is not filled in by Compose but by the shell in the container.
        string[] uses = [.. Regex.Matches(ReadComposeFile("docker-compose.yml"), $@"(?<!\$)\$\{{{name}\b[^}}]*\}}").Select(match => match.Value)];

        Assert.NotEmpty(uses);
        Assert.All(uses, use => Assert.StartsWith($"${{{name}:?", use));
        Assert.Contains($"\n{name}=\n", ReadComposeFile(".env.example"));
    }

    [Fact]
    public void Template_Should_NotContainSecrets() =>
        Assert.Empty(Regex.Matches(ReadComposeFile(".env.example"), @"^\w*(PASSWORD|KEY|SECRET|CONNECTION)\w*=.*\S.*$", RegexOptions.Multiline));

    /// <summary>
    /// Tests that services only get the secrets they need (L23). With the JWT key, the worker could log in as any user.
    /// With "env_file", MySQL would get all secrets.
    /// </summary>
    [Fact]
    public void Services_Should_OnlyGetNeededSecrets()
    {
        string compose = ReadComposeFile("docker-compose.yml");

        Assert.Equal(["hermes-api"], GetServices(compose).Where(service => service.Settings.Contains("JWT_SIGNING_KEY")).Select(service => service.Name));
        Assert.Equal(["hermes-api"], GetServices(compose).Where(service => service.Settings.Contains("HANGFIRE_DASHBOARD_PASSWORD")).Select(service => service.Name));
        Assert.DoesNotContain("env_file", compose);
        Assert.DoesNotContain("env_file", ReadComposeFile("docker-compose.infra.yml"));
    }

    /// <summary>
    /// Tests that only the website can be reached from other computers (L23). It also forwards the API requests (F6). MailHog, for example, shows the
    /// codes that confirm e-mail addresses to everyone. For development, "::1" is needed as well, because Windows tries it
    /// first for "localhost" and otherwise waits about 2 seconds per connection.
    /// </summary>
    [Theory]
    [InlineData("docker-compose.yml", false, "7016:7016")]
    [InlineData("docker-compose.infra.yml", true)]
    public void Ports_Should_OnlyBeOpenOnThisComputer(string fileName, bool needsIpv6, params string[] publicPorts)
    {
        string[] ports = [.. Regex.Matches(ReadComposeFile(fileName), @"^      - ""(.+)""", RegexOptions.Multiline).Select(match => match.Groups[1].Value)];
        string[] ipv4 = [.. ports.Where(port => port.StartsWith("127.0.0.1:")).Select(port => port["127.0.0.1:".Length..])];
        string[] ipv6 = [.. ports.Where(port => port.StartsWith("[::1]:")).Select(port => port["[::1]:".Length..])];

        Assert.NotEmpty(ipv4);
        Assert.Equal(needsIpv6 ? ipv4 : [], ipv6);
        Assert.Equal(publicPorts, ports.Where(port => !port.StartsWith("127.0.0.1:") && !port.StartsWith("[::1]:")));
    }

    /// <summary>
    /// Tests that everything except the one-time database migration restarts after a crash or reboot (L23), and that the
    /// website only starts when the API is ready.
    /// </summary>
    [Fact]
    public void Services_Should_RestartAutomatically()
    {
        (string Name, string Settings)[] services = GetServices(ReadComposeFile("docker-compose.yml"));

        Assert.Equal(["hermes-migrate"], services.Where(service => !service.Settings.Contains("\n    restart: unless-stopped\n")).Select(service => service.Name));
        Assert.Contains("GET /health/ready ", services.Single(service => service.Name == "hermes-api").Settings);
        Assert.Contains("hermes-api:\n        condition: service_healthy\n", services.Single(service => service.Name == "hermes-web").Settings);
    }

    /// <summary>
    /// Tests that the website starts together with everything else, reaches the API in the Docker network, and can be
    /// checked (F6). The API trusts the addresses of visitors that the website passes on, so its rate limits do not count
    /// all visitors together. Links in mails lead to the website by default.
    /// </summary>
    [Fact]
    public void Website_Should_ForwardRequestsToApi()
    {
        (string Name, string Settings)[] services = GetServices(ReadComposeFile("docker-compose.yml"));
        string website = services.Single(service => service.Name == "hermes-web").Settings;
        string api = services.Single(service => service.Name == "hermes-api").Settings;
        string worker = services.Single(service => service.Name == "hermes-worker").Settings;

        Assert.DoesNotContain("profiles:", website);
        Assert.Contains("\n      - ApiBaseUrl=http://hermes-api:5165\n", website);
        Assert.Contains("GET /login ", website);
        Assert.Contains("\n      - ForwardedHeaders__KnownNetworks__0=172.16.0.0/12\n      - ForwardedHeaders__KnownNetworks__1=192.168.0.0/16\n", api);
        Assert.All([api, worker], settings => Assert.Contains(
            "\n      - HermesSite__PublicBaseUrl=${PUBLIC_WEB_BASE_URL:-http://localhost:7016}"
                + "\n      - HermesSite__ApiBaseUrl=${PUBLIC_API_BASE_URL:-${PUBLIC_WEB_BASE_URL:-http://localhost:7016}}\n",
            settings));
        Assert.Contains("\nPUBLIC_WEB_BASE_URL=http://localhost:7016\n", ReadComposeFile(".env.example"));
    }

    /// <summary>
    /// Tests that a real mail server can be used, with an account and encryption (M14). Previously, only its address could
    /// be set. The API and the worker use the same contact address.
    /// </summary>
    [Fact]
    public void Worker_Should_SupportRealMailServers()
    {
        (string Name, string Settings)[] services = GetServices(ReadComposeFile("docker-compose.yml"));
        string worker = services.Single(service => service.Name == "hermes-worker").Settings;
        string api = services.Single(service => service.Name == "hermes-api").Settings;
        string template = ReadComposeFile(".env.example");

        foreach ((string setting, string variable, string defaultValue) in new[]
        {
            ("Email__EnableSsl", "MAIL_SSL", "false"),
            ("Email__Username", "MAIL_USERNAME", ""),
            ("Email__Password", "MAIL_PASSWORD", ""),
            ("Email__DefaultFromAddress", "MAIL_FROM", "hermes@example.com"),
            ("Email__DefaultReplyToAddress", "MAIL_REPLY_TO", "noreply@example.com"),
            ("HermesSite__SupportEmail", "SUPPORT_EMAIL", "support@example.com"),
        })
        {
            Assert.Contains($"\n      - {setting}=${{{variable}:-{defaultValue}}}\n", worker);
            Assert.Contains($"\n{variable}={defaultValue}\n", template);
        }

        Assert.Contains("\n      - HermesSite__SupportEmail=${SUPPORT_EMAIL:-support@example.com}\n", api);
        Assert.Equal(["hermes-worker"], services.Where(service => service.Settings.Contains("MAIL_PASSWORD")).Select(service => service.Name));
    }

    /// <summary>
    /// Tests that services get enough time to stop, e.g. to save data or finish sending a mail (L31). Docker's default is
    /// not reliable: it is usually 10 seconds, but only one with some versions of Docker Desktop. After that, Docker ends
    /// the service by force.
    /// </summary>
    [Theory]
    [InlineData("docker-compose.yml", "hermes-mysql", "1m")]
    [InlineData("docker-compose.yml", "hermes-api", "40s")]
    [InlineData("docker-compose.yml", "hermes-worker", "40s")]
    [InlineData("docker-compose.infra.yml", "hermes-mysql", "1m")]
    public void Services_Should_HaveEnoughTimeToStop(string fileName, string serviceName, string time) =>
        Assert.Contains(
            $"\n    stop_grace_period: {time}\n",
            GetServices(ReadComposeFile(fileName)).Single(service => service.Name == serviceName).Settings);

    /// <summary>
    /// Tests that the API and the worker send their metrics to Prometheus, which receives them with OTLP and adds a 0 at
    /// the start of each counter. Without that 0, the alerts would miss the first failure after a restart. The files that
    /// Prometheus, Alertmanager, and Grafana read must exist, or they would start without alerts or dashboards.
    /// </summary>
    [Fact]
    public void Monitoring_Should_ReceiveMetricsOfApiAndWorker()
    {
        (string Name, string Settings)[] services = GetServices(ReadComposeFile("docker-compose.yml"));
        string Settings(string name) => services.Single(service => service.Name == name).Settings;

        Assert.All(["hermes-api", "hermes-worker"], name => Assert.Contains(
            "\n      - OpenTelemetry__MetricsEndpoint=http://hermes-prometheus:9090/api/v1/otlp/v1/metrics\n", Settings(name)));
        Assert.Contains("\n      - --web.enable-otlp-receiver\n", Settings("hermes-prometheus"));
        Assert.Contains("\n      - --enable-feature=created-timestamp-zero-ingestion\n", Settings("hermes-prometheus"));
        Assert.Contains("\n      - --config.file=/etc/alertmanager/alertmanager.yml\n", Settings("hermes-alertmanager"));
        string[] mounted = [.. services.SelectMany(service => Regex.Matches(service.Settings, @"^      - \./(monitoring/[^:\s]+):", RegexOptions.Multiline))
            .Select(match => match.Groups[1].Value)];
        Assert.Equal(
            ["monitoring/prometheus.yml", "monitoring/alerts.yml", "monitoring/alertmanager.yml", "monitoring/grafana/provisioning", "monitoring/grafana/dashboards"],
            mounted);
        Assert.All(mounted, path => Assert.True(RepositoryFiles.Exists($"deploy/docker/{path}"), path));
    }

    /// <summary>
    /// Tests that the images of the monitoring have a fixed version. The integration tests start the same Prometheus, and
    /// a new version could rename metrics. Grafana only shows the dashboards to visitors without an account; it does not
    /// let them change anything, and it does not report to Grafana Labs.
    /// </summary>
    [Fact]
    public void Monitoring_Should_UseFixedVersions_AndOnlyShowDashboards()
    {
        (string Name, string Settings)[] services = GetServices(ReadComposeFile("docker-compose.yml"));
        string grafana = services.Single(service => service.Name == "hermes-grafana").Settings;

        foreach (string name in new[] { "hermes-prometheus", "hermes-alertmanager", "hermes-grafana" })
            Assert.Matches(@"\n    image: [a-z/]+:v?\d+\.\d+\.\d+\n", services.Single(service => service.Name == name).Settings);
        Assert.Contains("\n      - GF_AUTH_ANONYMOUS_ORG_ROLE=Viewer\n", grafana);
        Assert.Contains("\n      - GF_ANALYTICS_REPORTING_ENABLED=false\n", grafana);
        Assert.Contains("\n      - GF_ANALYTICS_CHECK_FOR_UPDATES=false\n", grafana);
    }

    private static (string Name, string Settings)[] GetServices(string compose) =>
        [.. Regex.Matches(compose, @"^  (hermes-[a-z]+):\n((?:(?:    .*)?\n)+)", RegexOptions.Multiline)
            .Select(match => (match.Groups[1].Value, "\n" + match.Groups[2].Value))];

    private static string ReadComposeFile(string fileName) => RepositoryFiles.Read("deploy", "docker", fileName);
}

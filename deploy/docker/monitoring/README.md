# Monitoring: metrics, dashboard, and alerts

`docker compose up -d` (Option B in the [README](../../../README.md)) starts three more services next to Hermes. They can only
be reached from this computer.

| Service | URL | What it does |
|---|---|---|
| **Grafana** | `http://localhost:3000` | Opens the dashboard **Hermes**. Everyone who can open the page sees it. To change settings, log in as `admin` (password `admin` at the first login). |
| **Prometheus** | `http://localhost:9090` | Stores the metrics for 30 days and checks the alerts every 30 seconds. `/alerts` shows which alerts are active. |
| **Alertmanager** | `http://localhost:9093` | Sends active alerts as mails, and again when they are over. Here, you can also silence an alert, e.g. during maintenance. |

The API and the worker send their metrics with OpenTelemetry (OTLP over HTTP) to Prometheus, about once a minute. The traces
still go to Jaeger (`http://localhost:16686`).

```
API ────┐  metrics (OTLP)                 alerts               mails
Worker ─┴───────────────► Prometheus ───────────► Alertmanager ─────► MailHog (http://localhost:8025)
                              ▲
                              └──── Grafana (dashboard)
```

## What Hermes measures

The meter `Hermes` (`src/Hermes.Application/Observability/HermesMetrics.cs`) counts what only Hermes knows. Prometheus stores
the names with underscores and the unit at the end:

| Metric in Prometheus | Labels | Meaning |
|---|---|---|
| `hermes_newsletters_total` | `result`: `sent`, `skipped`, `failed` | Newsletters that the worker handled. Skipped: there were no matching articles. Failed: after temporary errors, Hangfire tries again. |
| `hermes_newsletter_duration_seconds` | `result` | How long fetching the articles and sending one newsletter took (histogram, up to 90 seconds). |
| `hermes_mails_total` | `kind`: `verification`, `password_reset`; `result`: `sent`, `limited`, `failed` | Mails with codes and links. Limited: too many requests, so no mail was sent. |
| `hermes_scheduler_runs_total` | | Runs of the scheduler, once a minute. |
| `hermes_scheduler_queued_total` | | Newsletters that were due and were queued. |
| `hermes_scheduler_missed_total` | | Newsletters that were due for too long (`Newsletter__MaxCatchUpMinutes`), e.g. because the worker was stopped. They are planned again without sending. |

Besides, .NET measures the requests of the API (`http_server_request_duration_seconds`), the requests of the worker to the
news API (`http_client_request_duration_seconds`), and memory, CPU, and garbage collection of both (`dotnet_*`). Each value
has the label `service_name`: `Hermes.Api` or `Hermes.Worker`.

The counters report every result from the start, with 0, and Prometheus adds a 0 at the start of each series
(`--enable-feature=created-timestamp-zero-ingestion`). Without both, Prometheus would not count the first value of a new
series as an increase. After a restart of the worker, an alert would then miss all the newsletters that it finds missed in
its first run.

## Alerts

| Alert | Severity | When |
|---|---|---|
| `HermesSchedulerStopped` | critical | The scheduler has not run for 10 minutes, or the worker sends no values. No newsletter is sent. |
| `HermesApiDown` | critical | No values of the API for 5 minutes. Docker checks the API every 10 seconds, so there are always requests. |
| `HermesNewslettersFailing` | warning | A newsletter failed in the last 15 minutes. |
| `HermesNewslettersMissed` | warning | A newsletter was missed in the last 15 minutes. |
| `HermesMailsFailing` | warning | A mail with a code or link failed in the last 15 minutes, by kind. |
| `HermesApiErrors` | warning | More than 5 % of the requests ended with a server error (5xx) for 5 minutes. |
| `HermesApiSlow` | warning | 95 % of the requests took more than 1 second for 10 minutes. In the load test, it is about 30 ms. |

In this setup, the mails go to MailHog. For real mails, change the mail server, the sender, and the recipient in
[`alertmanager.yml`](alertmanager.yml), then run `docker compose restart hermes-alertmanager`.

`alerts.test.yml` tests each alert with made-up values: that it fires, and that it does not fire when it should not, e.g.
after a restart of the worker. The CI runs these tests, and so can you:

```bash
docker run --rm -v "$PWD/deploy/docker/monitoring:/m:ro" -w /m --entrypoint promtool prom/prometheus:v3.16.0 test rules alerts.test.yml
```

## Changing the dashboard

Grafana loads the dashboard from [`grafana/dashboards/hermes.json`](grafana/dashboards/hermes.json) and does not save changes
made in Grafana. To change it, edit this file, or change a copy of the dashboard in Grafana and export its JSON into the file.
Then run `docker compose restart hermes-grafana`.

The integration test `PrometheusMonitoringTests` starts the same Prometheus as `docker-compose.yml`, lets the API and the
worker send their metrics to it, and checks that every metric of the alerts and the dashboard arrives, and that every query
of the dashboard works. So a renamed metric fails the build instead of silently emptying a panel.

## Without Docker Compose

Development with `scripts/dev.ps1` (Option A) starts no Prometheus. To see the metrics there, start one with the settings
of this folder and set these values for the API and the worker, e.g. in their user secrets:

```
OpenTelemetry:Enabled = true
OpenTelemetry:MetricsEndpoint = http://localhost:9090/api/v1/otlp/v1/metrics
```

`OpenTelemetry:MetricsEndpoint` is the full address. Without it, the metrics go to `OpenTelemetry:OtlpEndpoint`, like the
traces.

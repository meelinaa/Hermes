# Hermes.Worker

**Hermes.Worker** is a **.NET Worker Service** for Hermes’s **scheduled newsletter pipeline**: on each Hangfire run it picks **due digest profiles**, fetches articles from **NewsAPI.org** via **`Hermes.Infrastructure`**, composes HTML with **`Hermes.Notifications`**, sends via **SMTP**, and persists results (**`NotificationLog`**, etc.) like the API.

**Hermes.Api** and the Blazor UI own **users, profiles, and verification over HTTP**; this project is the **server-side, always-on host** for **time-based mail delivery** (DB, keys, SMTP)—**not** a browser service worker. Verification **e-mails** can use the same SMTP/composition stack as digests; the verification **API** stays on **`Hermes.Api`**.

---

## Role in the solution

| Concern | Where it lives |
|--------|----------------|
| Due-time logic (weekdays, times, per-profile rows) | `Hermes.Application` (`INewsletterScheduleService`, `INewsletterDigestService`) |
| Database & EF Core | `Hermes.Infrastructure` (`HermesDbContext`, repositories) |
| News HTTP client (NewsAPI.org) | `Hermes.Infrastructure` (`INewsArticleProvider`: `NewsApiClient`, or `DemoNewsArticleProvider` in demo mode) |
| Email HTML + SMTP abstraction | `Hermes.Notifications` (`NewsletterHtmlService`, `IEmailProvider` / `SmtpEmailClient`) |
| Scheduler tick, outbox processing, cleanup jobs | `Hermes.Application` (`INewsletterSchedulerRunner`, `IOutboxMessageProcessor`, `IStaleNotificationReaper`, `IVerificationMailCleanup`) |
| **When to run** (recurring triggers + Hangfire server) | **This project** (Hangfire + MySQL storage) |

The worker is a thin **driving adapter**: it composes the adapter modules (`AddHermesPersistence`, `AddHermesNotifications`, ...) and the background use cases (`AddHermesBackgroundUseCases`) and lets Hangfire call **Application inbound ports**. It contains no business logic of its own.

---

## Scheduling model (Hangfire)

1. **Recurring jobs**  
   On startup, `Program.cs` calls `AddHermesRecurringJobs`, which registers recurring Hangfire jobs against **Application inbound ports**:
   - `INewsletterSchedulerRunner.RunAsync` every minute (`newsletter-scheduler`), using the newsletter time zone.
   - `IOutboxMessageProcessor.ProcessPendingMessagesAsync` every minute.
   - `IStaleNotificationReaper.RunAsync` every five minutes.
   - `IVerificationMailCleanup.RunAsync` every hour: deletes the records of verification e-mails older than 24 hours.

2. **Due detection**  
   `NewsletterSchedulerService` (Application) calls `INewsletterScheduleService.GetDueItemsAsync` for the current minute slot. Each **matching** `(userId, newsId)` pair represents **one** digest profile row, which means **one email per row**, not merged per user. Users **without a verified email address are skipped**; after verification, a slot missed by up to `Newsletter:MaxCatchUpMinutes` is still delivered.

3. **Background jobs**  
   For each due item, the use case calls the outbound port `INewsDigestJobService`; its Hangfire adapter (`NewsDigestJobWrapper`, Infrastructure) enqueues `NotificationJobService.SendNewsDigestAsync`, which delegates to `INewsletterDigestService.SendAsync`. That method applies **idempotency** (no duplicate send for the same user/news **minute slot** in UTC). If NewsAPI cannot answer the filters of an older subscription, the newsletter is skipped without a request, and a warning is logged (see [supported searches](../Hermes.Api/README.md#supported-searches)). If there is nothing to send, e.g. because there are no articles, the slot is stored as **`Skipped`** and is not tried again. If the subscription or its user has been deleted since the job was queued, the job does nothing. Hangfire repeats failed jobs up to three times, but not if a retry cannot help, e.g. when the daily limit of the news API is reached. In that case, the job is marked as failed right away (`PermanentJobFailureException`).

4. **Verification e-mails**
   Right before sending, `VerificationDigestService` records each e-mail in `verification_mails` and stores its code in the same transaction. This enforces the limit (60 seconds apart, at most 10 in 24 hours, per user and per address) for **every** trigger, even if jobs run in parallel. If sending fails, the record is removed, so the Hangfire retry is not blocked. The address is only stored as a **hash**. The records are kept when the account is deleted, because the limit could otherwise be bypassed, and deleted after 24 hours.

5. **Shared storage with the API**  
   Hangfire uses **MySQL** (`Hangfire.MySql` / `MySqlStorage`). By default, `ConnectionStrings:Hangfire` falls back to `ConnectionStrings:DefaultConnection`, so the API and worker share the **same** Hangfire tables. The API uses them to queue verification e-mails. Changed subscriptions do **not** start the scheduler, because it runs every minute anyway.

---
## Configuration

Settings are read from `appsettings.json`, `appsettings.{Environment}.json`, and environment variables. The **news API key is read from the `NewsApi:Key` configuration section.** Environment variables like `NewsApi__Key` are also supported.

| Section | Purpose |
|--------|---------|
| `ConnectionStrings:DefaultConnection` | MySQL for Hermes app data (required). |
| `ConnectionStrings:Hangfire` | Optional; if omitted, Hangfire uses `DefaultConnection`. |
| `NewsApi:Key` | API key from NewsAPI.org. Required unless demo mode is on; otherwise the worker does not start. Can be set in `appsettings.json` or via environment variables (e.g., `NewsApi__Key`). |
| `NewsApi:DemoMode` | `true`: newsletters contain made-up articles instead of real news. They have `[Demo]` in the subject and "Demo" as the category of each article. No request is sent to the news API, so the daily limit does not apply. Use the **same value for the API** (see [Demo mode](../../README.md#demo-mode-no-api-key-needed)). |
| `NewsApi:MaxDailyRequests` | Maximum number of requests to the news API per day (UTC, default 100). The worker and the API count their requests together in the `news_api_usage` table, so both need the **same value**. Once the limit is reached, the worker skips the remaining newsletters of that day. |
| `Email` | SMTP host, port, SSL, credentials, from/reply-to (see `EmailOptions`). |
| `Unsubscribe:SigningKey` | Secret for signing the unsubscribe links (required, at least 32 characters). Must be **identical to the API's value**, otherwise the API rejects the links. |
| `HermesSite` | Public URLs used in mails: `ApiBaseUrl` (unsubscribe link; `https`, except on localhost) and `PublicBaseUrl` (settings link). |
| `MailHog` | `BaseUrl` for logging the web UI hint; `SendSchedulerTestMailEachMinute` sends a tiny test mail each tick when `true` (local dev with [MailHog](https://github.com/mailhog/MailHog)). |

Local development often uses **MailHog** on **SMTP port 1025** and the web UI on **8025** (see `appsettings.json` defaults).

---

## How to run

**Prerequisites:** .NET SDK (same as the solution, **.NET 10**), a reachable **MySQL** instance, and (for full behavior) a **NewsAPI.org** key or demo mode, and SMTP (or MailHog).

From the worker project directory:

```bash
dotnet run --project src/Hermes.Worker/Hermes.Worker.csproj
```

Ensure `ConnectionStrings:DefaultConnection` matches your database and run **EF migrations** if the schema is not up to date (same as for `Hermes.Api`). Hangfire will create its tables in MySQL when the worker starts.

**Typical dev setup:** run **MySQL**, **MailHog**, **Hermes.Api**, **Hermes.WebFrontend**, and **Hermes.Worker** together so you can change profiles in the UI and see digests appear in MailHog.

---

## Automated tests

Worker-facing behaviour is covered mainly by **`Hermes.UnitTests`**: e.g. **`NewsletterSchedulerTests`**, **`NewsletterScheduleServiceTests`**, **`NewsletterDigestServiceTests`**, plus persistence helpers such as **`HermesDbContextTests`** where they touch notification-window queries. Run the full suite from the repository root:

```bash
dotnet test Hermes.slnx
```

**`Hermes.IntegrationTests`** also contains **`WorkerEndToEndTests`**. They start the real worker with its own `appsettings.json`, together with the real API, MySQL, Redis, and MailHog (Docker). Only the network access of the news API client is replaced. The tests cover:

- the whole path from registration to the delivered newsletter
- two workers that get the same newsletter slot three times but send only one mail
- a retry after a failed delivery
- a marked newsletter in demo mode without an API key
- all recurring jobs

The tests use the same `AddHermesWorker` and `AddHermesRecurringJobs` as `Program.cs`, so new services and recurring jobs belong there. Update the expected job IDs in the tests when you add a recurring job.

---

## Operations and production notes

- **Tick frequency:** The code uses **every minute** so due times align with minute granularity. For production you might switch to a less aggressive cron or a dedicated queue strategy; the **due-selection logic** in application services should remain the source of truth.
- **Time zones:** The scheduler uses `Newsletter:TimeZoneId`. If the host does not know this time zone, it does **not start**. Use the same valid ID for the API and the worker.
- **Secrets:** Do not commit API keys or SMTP passwords; use **user secrets**, environment variables, or a secret manager.
- **Observability:** Structured logs are emitted from `NewsletterSchedulerService` and `NotificationJobService` (Application); notification outcomes are also persisted for auditing.

---

## Project layout (this folder)

| Path | Responsibility |
|------|----------------|
| `Program.cs` | Builds and runs the host: logging, OpenTelemetry, `AddHermesWorker`, `AddHermesRecurringJobs`. |
| `Hosting/WorkerServiceCollectionExtensions.cs` | Composition root: options binding, adapter modules (`AddHermesPersistence`, `AddHermesNotifications`, `AddHermesNewsApiClient`, ...), `AddHermesBackgroundUseCases`, Redis rate limiting, Hangfire server + MySQL storage. |
| `Hosting/RecurringJobHostExtensions.cs` | `AddHermesRecurringJobs`: registers all recurring jobs against Application inbound ports. |
| `Hosting/OpenTelemetryWorkerHostBuilderExtensions.cs`, `Hosting/WorkerSerilog*.cs` | Tracing, metrics, and structured logging setup. |
| `Filters/Hangfire/` | Server-side Hangfire filters (correlation id, trace context). |
| `Logging/MailHogLogExtensions.cs` | SMTP/MailHog startup hints. |

For REST routes and OpenAPI, see [`Hermes.Api/README.md`](../Hermes.Api/README.md). For the Blazor client, see [`Hermes.WebFrontend/README.md`](../Hermes.WebFrontend/README.md). For the overall product and repository map, see the [root `README.md`](../../README.md), including **[Documentation assets](../../README.md#documentation-assets-screenshots--diagrams)** covering MailHog/SMTP previews and Hangfire-oriented diagrams alongside `docs/assets/screenshots/` PNGs.

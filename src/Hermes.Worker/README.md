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
| Email content (HTML and plain text) + SMTP abstraction | `Hermes.Notifications` (`NewsletterRenderer`, `VerificationRenderer`, `PasswordResetRenderer`, `IEmailProvider` / `SmtpEmailClient`) |
| Scheduler tick, outbox processing, cleanup jobs | `Hermes.Application` (`INewsletterSchedulerRunner`, `IOutboxMessageProcessor`, `IStaleNotificationReaper`, `IVerificationMailCleanup`, `IOldDataCleanup`) |
| **When to run** (recurring triggers + Hangfire server) | **This project** (Hangfire + MySQL storage) |

The worker is a thin **driving adapter**: it composes the adapter modules (`AddHermesPersistence`, `AddHermesNotifications`, ...) and the background use cases (`AddHermesBackgroundUseCases`) and lets Hangfire call **Application inbound ports**. It contains no business logic of its own.

---

## Scheduling model (Hangfire)

1. **Recurring jobs**  
   On startup, `Program.cs` calls `AddHermesRecurringJobs`, which registers recurring Hangfire jobs against **Application inbound ports**:
   - `INewsletterSchedulerRunner.RunAsync` every minute (`newsletter-scheduler`). Each subscription stores its next slot in UTC, planned in the time zone of its owner.
   - `IOutboxMessageProcessor.ProcessPendingMessagesAsync` every minute: handles events that the API could not handle right after saving them, e.g. because it stopped. It skips messages from the last 30 seconds, so the API and the worker do not handle the same event. If several workers run at the same time, each message is locked by one of them.
   - `IOutboxMessageProcessor.DeleteFinishedMessagesAsync` every hour: deletes messages older than 7 days if they have been processed or have failed five times. Messages only contain IDs, no personal data.
   - `IStaleNotificationReaper.RunAsync` every five minutes.
   - `IVerificationMailCleanup.RunAsync` every hour: deletes the records of verification e-mails and e-mails with a link for a new password older than 24 hours.
   - `IOldDataCleanup.RunAsync` every day at 3:00 (UTC): deletes the tokens of ended sessions and the log of deliveries older than 90 days.

2. **Due detection**  
   `NewsletterSchedulerService` (Application) calls `INewsletterScheduleService.GetDueItemsAsync` for the current minute slot. Each **matching** `(userId, newsId)` pair represents **one** digest profile row, which means **one email per row**, not merged per user. Users **without a verified email address are skipped**; after verification, a slot missed by up to `Newsletter:MaxCatchUpMinutes` is still delivered.

3. **Background jobs**  
   For each due item, the use case calls the outbound port `INewsDigestJobService`; its Hangfire adapter (`NewsDigestJobWrapper`, Infrastructure) enqueues `NotificationJobService.SendNewsDigestAsync`, which delegates to `INewsletterDigestService.SendAsync`. That method applies **idempotency** (no duplicate send for the same user/news **minute slot** in UTC). If NewsAPI cannot answer the filters of an older subscription, the newsletter is skipped without a request, and a warning is logged (see [supported searches](../Hermes.Api/README.md#supported-searches)). If there is nothing to send, e.g. because there are no articles, the slot is stored as **`Skipped`** and is not tried again. If the subscription or its user has been deleted since the job was queued, the job does nothing. Hangfire repeats failed jobs up to three times, but not if a retry cannot help, e.g. when the daily limit of the news API is reached. In that case, the job is marked as failed right away (`PermanentJobFailureException`).

   Hangfire stores the class, method, and parameters of a job. If you need to rename any of them, keep the old method until no such jobs are left, or queued e-mails are never sent. `JobContractTests` lists all jobs that Hermes creates, the three that the API queues and the six recurring ones, and fails if a class, method, parameter, or ID changes. `QueuedJobTests` also runs stored jobs from a real database.

   If the worker crashes, its jobs start again **five minutes after their start** (`InvisibilityTimeout`; the default of Hangfire.MySqlStorage is 30 minutes). This must always be longer than the four minutes for which a newsletter is reserved. Otherwise, its job would skip it. Nothing else would send it either, because the scheduler's next job for this slot only plans the next slot. The interrupted attempt counts as failed, and there are at most three attempts per slot. So a newsletter that makes the worker crash cannot do this again and again. If the worker crashes after the mail server has accepted a mail but before the result is saved, the mail is sent again.

   Newsletters have their own queue (`newsletters`) with 10 threads, also when they are repeated (`NewsletterQueueFilter`). All other jobs use the default queue with 5 threads. So many or slow newsletters do not hold up verification e-mails and recurring jobs.

4. **Verification e-mails**
   Right before sending, `VerificationDigestService` records each e-mail in `verification_mails` and stores its code in the same transaction. This enforces the limit (60 seconds apart, at most 10 in 24 hours, per user and per address) for **every** trigger, even if jobs run in parallel. If sending fails, the record is removed, so the Hangfire retry is not blocked. The address is only stored as a **hash**. Dots and everything after `+` in front of the `@` are left out, because many providers ignore them (`VerificationMail.HashRecipient`). The records are kept when the account is deleted, because the limit could otherwise be bypassed, and deleted after 24 hours. Newsletters greet users by name. These e-mails do not, because the address may belong to somebody else.

   **E-mails with a link for a new password** work the same way (`PasswordResetDigestService`), with their own limit, so they do not block verification codes. The link contains 32 random bytes behind `#`. Only an HMAC of them is stored (key derived from `Unsubscribe:SigningKey`), with the time when the link expires (60 minutes). Each new mail replaces the previous link. If somebody requests a link for an address without an account, the API queues the job with the id 0, so the answer and its timing do not show whether the address exists. The worker then does nothing.

5. **Shared storage with the API**  
   Hangfire uses **MySQL** (`Hangfire.MySql` / `MySqlStorage`). By default, `ConnectionStrings:Hangfire` falls back to `ConnectionStrings:DefaultConnection`, so the API and worker share the **same** Hangfire tables. The API uses them to queue verification e-mails. Changed subscriptions do **not** start the scheduler, because it runs every minute anyway. The storage does not tell the worker about new jobs, so each thread checks for them every 2 seconds.

   The API shows these jobs in the **Hangfire dashboard** at `/hangfire`: scheduled, running, failed, and recurring jobs, and the running workers (see [the API README](../Hermes.Api/README.md#hangfire-dashboard)).

   On startup, the worker changes the column `HangfireSet.Score` from `FLOAT` to `DOUBLE` if necessary (`HangfireScoreColumn`), so the database user needs the `ALTER` permission. The column contains when jobs are due, and `FLOAT` rounds these times to 128 seconds. Jobs would start late or be left out ([Hangfire.MySqlStorage #31](https://github.com/arnoldasgudas/Hangfire.MySqlStorage/issues/31)).

### How a newsletter is delivered

```mermaid
sequenceDiagram
    participant S as Scheduler
    participant H as Hangfire
    participant J as Newsletter job
    participant D as MySQL
    participant N as NewsAPI.org
    participant M as Mail server

    loop Every minute
        S->>D: Find due newsletters of verified users
        S->>H: Queue a job for each newsletter and slot
    end

    H->>J: Start the job (each worker runs up to 10 at once)
    J->>D: Reserve the slot for 4 minutes
    alt The slot is finished or another job is sending it
        J->>D: Plan the next slot
    else The slot is reserved
        J->>D: Load the user and the newsletter
        J->>D: Count the request (daily limit)
        J->>N: Load the articles
        J->>M: Send the mail (up to 4 attempts)
        J->>D: Save the result (sent, skipped, or failed)
        J->>D: Plan the next slot
    end

    Note over H,J: After an error, Hangfire repeats the job up to 3 times,<br/>unless this cannot help, e.g. if the mailbox does not exist.
    Note over H,J: If the worker crashes, the job starts again<br/>5 minutes after its start.
```

---
## Configuration

Settings are read from `appsettings.json`, `appsettings.{Environment}.json`, and environment variables. The **news API key is read from the `NewsApi:Key` configuration section.** Environment variables like `NewsApi__Key` are also supported.

| Section | Purpose |
|--------|---------|
| `ConnectionStrings:DefaultConnection` | MySQL for Hermes app data (required). |
| `ConnectionStrings:Hangfire` | Optional; if omitted, Hangfire uses `DefaultConnection`. |
| `ConnectionStrings:Redis` | Redis counts for all workers together, so they send at most five mails and start at most five news searches per second. Without Redis, each worker counts on its own. |
| `NewsApi:Key` | API key from NewsAPI.org. Required unless demo mode is on; otherwise the worker does not start. Can be set in `appsettings.json` or via environment variables (e.g., `NewsApi__Key`). |
| `NewsApi:DemoMode` | `true`: newsletters contain made-up articles instead of real news. They have `[Demo]` in the subject and "Demo" as the category of each article. No request is sent to the news API, so the daily limit does not apply. Use the **same value for the API** (see [Demo mode](../../README.md#demo-mode-no-api-key-needed)). |
| `NewsApi:MaxDailyRequests` | Maximum number of requests to the news API per day (UTC, default 100). The worker and the API count their requests together in the `news_api_usage` table, so both need the **same value**. Once the limit is reached, the worker skips the remaining newsletters of that day. |
| `Email` | Mail server, encryption, account, sender, address for replies, timeout, and the pause before another attempt (see `EmailOptions` and [Sending mails](#sending-mails)). |
| `Unsubscribe:SigningKey` | Secret for signing the unsubscribe links and protecting verification codes and links for a new password (required, at least 32 characters). Must be **identical to the API's value**, otherwise the API rejects the links and codes. |
| `HermesSite` | Public URLs used in mails: `ApiBaseUrl` (unsubscribe link; `https`, except on localhost) and `PublicBaseUrl` (settings link). |

Local development often uses **MailHog** on **SMTP port 1025** and the web UI on **8025** (see `appsettings.json` defaults).

---

## Sending mails

- **Temporary problems** (codes 400 to 499, broken connections, timeouts): the worker tries up to three more times, with the same message ID. If this does not help, Hangfire repeats the whole job later.
- **Rejected mails** (codes 500 to 599, e.g. an unknown mailbox): the job fails without another attempt. Repeating it would use another news request and could harm the reputation of the sender.
- **Wrong password:** the worker does not try again right away, because this could lock the account. Hangfire repeats the job later.
- **Rate limit:** if there are more than five mails per second, they wait for up to 30 seconds. Each attempt counts.
- **Stopping the worker:** once a mail is being transferred, it is finished and its result is saved. Otherwise, it would be unclear whether the server has accepted it, and the next attempt could send it again.
- **Time limits:** preparing a newsletter takes at most 90 seconds, and its transfer at most two minutes. Servers may check the whole mail before they respond. With a shorter limit, the worker would send it again although the server has accepted it ([RFC 5321](https://www.rfc-editor.org/rfc/rfc5321#section-4.5.3.2.6)). Together, both limits are always shorter than the four minutes during which no other job may send the same newsletter. Tests check this, so adjust them together.

`SmtpErrors` (`Hermes.Notifications`) decides which problems are temporary, and `AddHermesMailDelivery` contains the number of attempts and the limits.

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

Worker-facing behaviour is covered mainly by **`Hermes.UnitTests`**: e.g. **`NewsletterSchedulerServiceTests`**, **`NewsletterScheduleServiceTests`**, **`NewsletterDigestServiceTests`**. **`Hermes.IntegrationTests`** tests the database code with MySQL (e.g. **`NotificationLogSlotReservationIntegrationTests`** and **`NewsletterNextSlotIntegrationTests`**) and the whole worker (**`WorkerEndToEndTests`**). Run the full suite from the repository root:

```bash
dotnet test Hermes.slnx
```

**`Hermes.IntegrationTests`** also contains **`WorkerEndToEndTests`**. They start the real worker with its own `appsettings.json`, together with the real API, MySQL, Redis, and MailHog (Docker). Only the network access of the news API client is replaced. The tests cover:

- the whole path from registration to the delivered newsletter
- two workers that get the same newsletter slot three times but send only one mail
- a retry after a failed delivery, but not after the mail server has rejected the mail
- stopping the worker before or while it sends mails, without losing any or sending them twice
- a worker without Redis
- a marked newsletter in demo mode without an API key
- all recurring jobs

**`WorkerMailTests`** check retries, the rate limit, and encryption with the real worker and a small mail server (`FakeSmtpServer`) that causes problems on purpose.

**`MailTests`** in **`Hermes.BrowserTests`** check both mails with axe, e.g. the contrast of all texts. In the templates (`Hermes.Notifications`), tables that are only for the layout need `role="presentation"`. Images of articles have an empty `alt` text, because screen readers would otherwise read the title twice.

The tests use the same `AddHermesWorker` and `AddHermesRecurringJobs` as `Program.cs`, so new services and recurring jobs belong there. Update the expected job IDs in the tests when you add a recurring job.

---

## Operations and production notes

- **Tick frequency:** The scheduler runs **every minute**, because send times are set to the minute. Hangfire checks every 15 seconds which recurring jobs are due, so newsletters start up to about 20 seconds after their send time.
- **Time zones:** Send times apply in the time zone of each user (`users.TimeZoneId`, an IANA name), or in `Newsletter:TimeZoneId` for users without one. After each newsletter, the next slot is planned in the owner's time zone, which is read in the same query. Changing the time zone plans all subscriptions of the user again (`PUT /api/v1/users/{id}/time-zone`). Old subscriptions without a planned slot are only matched by the weekday and time of the server for users without their own time zone. If the host does not know `Newsletter:TimeZoneId`, it does **not start**. Use the same valid ID for the API and the worker.
- **Secrets:** Do not commit API keys or SMTP passwords; use **user secrets**, environment variables, or a secret manager.
- **E-mail formats:** Each e-mail contains HTML and plain text with the same content. If you change a text or link in a template, also change the matching `…TextHelper`. `MailTextTests` fails if something is missing in the plain text.
- **Finding requests:** Log entries of a job end with the correlation ID of the request that started it. With OpenTelemetry (on by default), they also contain its trace ID. Traces contain the database queries and requests to other services, e.g. to the news API, but not what users search for.
- **Observability:** Structured logs are emitted from `NewsletterSchedulerService` and `NotificationJobService` (Application); notification outcomes are also persisted for auditing. The meter `Hermes` counts sent, skipped, and failed newsletters with their duration, mails with codes and links, and the runs, queued, and missed newsletters of the scheduler. With `OpenTelemetry:MetricsEndpoint`, the worker sends them to Prometheus, where a dashboard and alerts use them (see [Monitoring](../../deploy/docker/monitoring/README.md)).

---

## Project layout (this folder)

| Path | Responsibility |
|------|----------------|
| `Program.cs` | Builds and runs the host: logging, OpenTelemetry, `AddHermesWorker`, `AddHermesRecurringJobs`. |
| `Hosting/WorkerServiceCollectionExtensions.cs` | `AddHermesWorker`: lists everything that the worker installs, one line per topic. |
| `Hosting/DependencyInjection/` | The code behind this list, one file per topic: options, adapters (database, Redis, news API), mails with their attempts and limits, and the two Hangfire servers (newsletters and all other jobs). |
| `Hosting/Support/` | Helpers for these files: connection strings, storage for the jobs, shared rate limits, and the addresses for OpenTelemetry. |
| `Hosting/RecurringJobHostExtensions.cs` | `AddHermesRecurringJobs`: registers all recurring jobs against Application inbound ports. |
| `Hosting/OpenTelemetryWorkerHostBuilderExtensions.cs`, `Hosting/SerilogWorkerHostBuilderExtensions.cs`, `Hosting/SmtpSettingsLogHostExtensions.cs` | Tracing, metrics, and the log, including the settings for the mail server on startup. |
| `Filters/Hangfire/` | Hangfire filters: queue for newsletters, correlation id, trace context. |
| `Logging/SmtpLogExtensions.cs` | Logs the settings for the mail server on startup, and a warning if the password is sent without encryption. |

For REST routes and OpenAPI, see [`Hermes.Api/README.md`](../Hermes.Api/README.md). For the Blazor client, see [`Hermes.WebFrontend/README.md`](../Hermes.WebFrontend/README.md). For the overall product and repository map, see the [root `README.md`](../../README.md). Screenshots, e.g. of MailHog and the Hangfire dashboard, are in [docs/assets/screenshots](../../docs/assets/screenshots).

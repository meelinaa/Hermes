<div align="center">
  <img width="100%" alt="Hermes Banner" src="https://github.com/user-attachments/assets/f29cfdb8-0b8b-4607-9979-e94c57d7fbb5" />

  # Hermes
  
  **A performant, personalized news digest service for tailored news updates.**

  [![Build Status](https://github.com/meelinaa/Hermes/actions/workflows/ci-cd.yml/badge.svg)](https://github.com/meelinaa/Hermes/actions/workflows/ci-cd.yml)
  ![.NET 10](https://img.shields.io/badge/.NET-10.0-512BD4?logo=dotnet)
  ![Blazor](https://img.shields.io/badge/Blazor-WASM-512BD4?logo=blazor)
  ![MySQL](https://img.shields.io/badge/MySQL-8.4-4479A1?logo=mysql&logoColor=white)
  ![Docker](https://img.shields.io/badge/Docker-Compose-2496ED?logo=docker&logoColor=white)
  ![License](https://img.shields.io/badge/License-MIT-green.svg)
</div>

<br />

> **New here?** [Hermes in 5 minutes](QUICKSTART.md) gets it running and shows where to read on.

Hermes solves the problem of daily information overload: Using a modern **Blazor Web-Frontend**, you precisely configure **which** news you care about (keywords, countries, languages, categories) and **when** you want to receive them. 

Behind the scenes, a robust **.NET 10 Hexagonal Architecture** takes care of the rest: A dedicated background worker fetches the relevant articles on schedule via *NewsAPI.org*, generates clean, responsive HTML emails, and reliably delivers them to your inbox via SMTP.

---

## ✨ Features at a Glance

- **Interactive Live Feed Explorer (`/feed`):** Search and filter real-time global news across multiple categories, languages, and countries with instant previews and direct one-click conversion into automated email digests.
- **Personalized Digest Profiles (`/news-settings`):** Subscribe to unlimited customized topics (e.g., "AI and Cloud Computing", "Economy in Europe") and tailor your news streams to your exact interests.
- **Granular Dispatch Schedules:** Define exact delivery days of the week and multiple daily delivery times per subscription profile, in each user's own time zone.
- **Swiss Poster Design System:** High-contrast, responsive typography with seamless light and dark mode toggling, built on its own design tokens without a CSS framework.
- **Secure Identity & Verification:** Full profile control with JWT authentication, BCrypt password hashing, refresh token rotation, 6-digit email ownership verification, a link by mail to set a new password, and optional two-factor sign-in with an authenticator app and recovery codes.
- **Responsive HTML Email Newsletters:** Structured, beautifully formatted email digests with full deep-link article references delivered via background workers.
- **Complete Observability & Audit Logs:** Structured Serilog logging, correlation ID tracing, OpenTelemetry traces and metrics, a Grafana dashboard, alerts by mail (Prometheus and Alertmanager), and complete notification dispatch audit logs, which users see as the delivery history of each newsletter.

---

## 🏗️ Architecture & Design

Hermes is built as a modular, decoupled system following the **Hexagonal Architecture (Ports and Adapters)** pattern.

```mermaid
flowchart TD
    User(["User"]) -->|"HTTP / Blazor WASM"| Web["Hermes.WebFrontend\n(Blazor WASM, Swiss UI)"]
    Web -->|"Forwards /api (REST, JWT)"| API["Hermes.Api\n(Controllers, Auth, OpenAPI)"]
    
    API -->|"Reads / Writes"| DB[("MySQL 8.4\n(Hermes DB & Hangfire Storage)")]
    API -->|"Live Searches"| NewsAPI["NewsAPI.org\n(Top Headlines & Everything)"]
    
    Worker["Hermes.Worker / Hangfire\n(Scheduled Background Jobs)"] -->|"Polls Due Jobs"| DB
    Worker -->|"Shares Rate Limits"| Redis[("Redis")]
    Worker -->|"Searches for Newsletters"| NewsAPI
    Worker -->|"Render Digest"| Notif["Hermes.Notifications\n(NewsletterRenderer, SmtpEmailClient)"]
    Notif -->|"Send Mail (SMTP)"| MailHog["MailHog / SMTP Server"]
```

### Key Architectural Decisions
- **Hexagonal Architecture (Ports & Adapters):** Domain entities (`Hermes.Domain`) and business use cases (`Hermes.Application`) are strictly isolated from third-party libraries and storage mechanisms. Infrastructure implementations (`Hermes.Infrastructure`) implement inbound and outbound ports as pluggable adapters.
- **Hangfire Scheduler with MySQL Storage:** Background email dispatches are scheduled and processed through Hangfire, backed by MySQL for persistence and automatic retries.
- **Dynamic News Provider Integration:** The news client chooses the NewsAPI endpoint that supports the filters: `/v2/top-headlines` for English news by category or from the US, and `/v2/everything` for keywords in 14 languages. Live searches and newsletters use the same query, so a newsletter contains what the live search shows (see [supported searches](src/Hermes.Api/README.md#supported-searches)).
- **Decoupled Blazor WebAssembly Client:** The frontend runs client-side in the browser and uses a dedicated MVVM pattern. Its website forwards all requests to the REST API and keeps the tokens in cookies that scripts cannot read.
- **Built-in Observability:** Default integration of structured logging (Serilog), correlation IDs, health checks (`/health/live`, `/health/ready`), and OpenTelemetry. The API and the worker report what they do (e.g. sent, skipped, and failed newsletters) to Prometheus. Grafana shows it, and Alertmanager sends alerts by mail (see [Monitoring](deploy/docker/monitoring/README.md)).

### Repository Layout

```text
Hermes/
├── src/                          Production code (one folder per deployable / library)
│   ├── Hermes.Contracts/         Constants that the API and the app share: limits, problem types, page paths
│   ├── Hermes.Domain/            Entities, value objects, domain events (only depends on Hermes.Contracts)
│   ├── Hermes.Application/       Use cases, ports (inbound/outbound), DTOs
│   ├── Hermes.Infrastructure/    EF Core, repositories, external API adapters
│   ├── Hermes.Notifications/     E-mail rendering (HTML and plain text) and SMTP delivery
│   ├── Hermes.Api/               REST API host (composition root)
│   ├── Hermes.Worker/            Hangfire background worker host
│   ├── Hermes.WebFrontend/       Website: serves the app, manages sessions, forwards API requests
│   └── Hermes.WebFrontend.Client/  Blazor WebAssembly client
├── tests/                        All automated tests (mirrors src/)
│   ├── Hermes.BrowserTests/      Tests in a real browser (Playwright)
│   ├── Hermes.UnitTests/         Unit + architecture tests (Api, Application, Domain, Infrastructure, ...)
│   ├── Hermes.IntegrationTests/  Testcontainers-based API/DB integration tests
│   ├── Hermes.WebFrontend.Client.Tests/  bUnit component tests + web host tests
│   └── Hermes.WebFrontend.JsTests/  JavaScript tests (Node.js, no packages)
├── deploy/
│   └── docker/                   Dockerfiles, docker-compose (full stack + infra only), .env.example
├── docs/
│   ├── adr/                      Architecture Decision Records
│   ├── api/                      API description (openapi.json) and example requests
│   ├── assets/                   Screenshots and sample artifacts used by the READMEs
│   └── guides/                   Longer-form guides (e.g. interview guide)
├── scripts/                      Developer tooling (dev.ps1 / dev.cmd all-in-one runner)
├── .config/                      Tools (Stryker.NET, ReportGenerator)
├── .github/workflows/            CI/CD pipeline and mutation tests
├── Directory.Build.props         Settings of all projects (target framework, nullable, analyzers, code coverage)
├── Directory.Build.targets       Keeps local development settings out of published apps
├── Directory.Packages.props      Versions of all NuGet packages
├── global.json                   Version of the .NET SDK
├── Hermes.sln / Hermes.slnx      Solution files with the same projects, in the folders src and tests (SolutionFileTests check this)
└── README.md
```

### Hexagon Conventions

```text
Hermes.Contracts/         Constants that the API, the domain, and the app share (no dependencies, also loaded by the browser)
Hermes.Domain/            Entities/ ValueObjects/ Events/ Exceptions/ Enums/ Services/ (pure domain logic, no packages)
Hermes.Application/
├── Ports/Inbound/        Use-case contracts called by driving adapters (controllers, Hangfire jobs)
├── Ports/Outbound/       Persistence/ Messaging/ Notifications/ Security/ External/ - implemented by adapters
├── Services/             Use cases implementing the inbound ports
└── DependencyInjection   AddHermesInteractiveUseCases() / AddHermesBackgroundUseCases()
Hermes.Infrastructure/
├── Adapters/Outbound/    Persistence/ (EF Core, Outbox, Repositories) Messaging/ (Hangfire, events) External/ Security/ RateLimiting/
└── DependencyInjection   AddHermesPersistence() / AddHermesSecurityAdapters() / AddHermesHangfireJobAdapters() / AddHermesNewsApiClient()
Hermes.Notifications/
├── Adapters/Outbound/    Email/ (SMTP) Rendering/ (HTML templates, plain text)
└── DependencyInjection   AddHermesNotifications()
Hermes.Api / Hermes.Worker  Driving adapters + composition roots; they only call inbound ports and compose modules
```

These rules are enforced by `tests/Hermes.UnitTests/Architecture` (NetArchTest + DI composition checks): the core has no framework
dependencies, controllers only use inbound ports, inbound ports are implemented only by Application use cases, and hosts do not
reference each other. Only the job adapter, the filters of the worker, and the setup of both hosts use Hangfire. Repositories
are internal, so other projects can only use their ports. Each repository implements exactly one small port, e.g. `IUserStore` or `IUserVerificationStore`, so each use case only depends on what it needs. The website and the app never reference the backend. They only share `Hermes.Contracts` with it, so limits, problem types, and page paths are defined once.

### Project Structure
- **`Hermes.Contracts`:** Constants that the API, the domain, and the app must agree on: limits of inputs (`UserLimitConstants`, `NewsletterSubscriptionLimitConstants`), problem types (`HermesProblemTypeConstants`), and paths of pages (`WebsitePathConstants`). It has no dependencies, so the browser can load it.
- **`Hermes.Domain`:** Core business entities (`User`, `NewsletterSubscription`, `NotificationLog`), value objects (`UserId`, `NewsletterId`, `EmailAddress`), and enums.
- **`Hermes.Application`:** Use cases, service contracts (inbound/outbound ports), DTOs, and scheduling orchestration.
- **`Hermes.Infrastructure`:** Persistence adapters (EF Core MySQL `HermesDbContext`, repositories), the NewsAPI.org client, and BCrypt password hasher.
- **`Hermes.Api`:** REST API endpoints, JWT token provider, authorization policies, FluentValidation, and OpenAPI specifications.
- **`Hermes.Worker`:** Background host managing Hangfire queues, recurring jobs, and automated digest dispatching.
- **`Hermes.Notifications`:** Emails as HTML and plain text (`NewsletterRenderer`, `VerificationRenderer`) and SMTP delivery (`SmtpEmailClient`) as outbound adapters.
- **`Hermes.WebFrontend`:** Blazor WebAssembly client application featuring the Swiss Poster design system, MVVM architecture, and live feed explorer.

---

## 📸 Implementation Breakdown & Walkthrough

> [!TIP]
> **Universal Dark Mode Support:** All user interfaces across Hermes (Authentication, Home Dashboard, Live Feed, Subscription Management, and Profile Settings) feature a unified **Swiss Poster Design System** with instant **Light & Dark Mode** switching via the top navigation bar (`ThemeToggle`), automatically persisted in browser storage and synchronized with system preferences.

### 1. Authentication & User Management
- **Registration & Login:** Secure authentication with short-lived JWT tokens and opaque refresh token rotation, styled in both light and dark poster layouts. The website keeps the tokens in cookies that no script can read ([ADR-004](docs/adr/ADR-004-session-cookies-backend-for-frontend.md)).
- **Email Verification:** Six-digit security codes with automated verification emails. To prevent spam, these emails are limited per user and per address (at least 60 seconds apart, at most 10 in 24 hours).
- **Forgot Password (`/forgot-password`):** Sends a link to set a new password. It works once, for 60 minutes, and only from the newest mail. The page gives the same answer for every address, so nobody learns which ones have an account. The secret is behind `#` in the link, so it never reaches a server log, and the page removes it from the address bar. A new password ends the sessions on all devices, and the address counts as verified, because the link arrived there. These mails have their own limits (at least 60 seconds apart, at most 10 in 24 hours).
- **Two-Factor Sign-In:** Optional, in the profile. It works with any authenticator app (TOTP, RFC 6238), e.g. Google Authenticator, Microsoft Authenticator, or 1Password: the profile shows a QR code and the key for typing it in, and the first code turns it on. From then on, the login page asks for a code after the password was right. Each code works once, also if two sign-ins use it at the same moment, and after 5 wrong codes in a row, codes are not checked for 15 minutes. 10 recovery codes, each working once, help if the phone is lost; the profile can replace them. The secret is stored encrypted (AES-GCM) and only works for its user, and the recovery codes only as hashes. If `Unsubscribe__SigningKey` changes, the codes of the apps stop working, but the recovery codes still work.
- **Sign-Out:** Ends the session on this device only. The profile page can also end the sessions on all devices.
- **Profile Security:** Changing the email address or password and deleting the account need the current password. As when signing in, 8 attempts per minute are possible.

![Hermes login page in the auth layout.](docs/assets/screenshots/LoginPage.png)

![Registration page before submit.](docs/assets/screenshots/RegisterPage.png)

![Registration page with fields filled.](docs/assets/screenshots/FilledOutRegisterPage.png)

![Modal for entering the e-mail verification code.](docs/assets/screenshots/VerificationPopup.png)

![MailHog web UI showing a Hermes verification e-mail.](docs/assets/screenshots/MailHogVerificationCode.png)

---

### 2. Home Dashboard (`/home`)
- One **poster for each newsletter** (Swiss Poster 2.0): the next delivery in large digits, its status, the weekdays, times, and topics, and a 24-hour clock with a mark for each send time. A click opens its settings, and going back or saving returns to the home page. Without newsletters, the page offers to create the first one.
- On wide screens, the vertical "hermes" rail stays on the left. Below 1200 px, it disappears, so the posters get the space.
- On phones (up to 900 px), a **burger menu** replaces the links of the navigation.

![Hermes home after sign-in.](docs/assets/screenshots/HomePage.png)

![Hermes home in the dark design.](docs/assets/screenshots/HomePageDark.png)

![Hermes home on a phone.](docs/assets/screenshots/HomePagePhone.png)

![The open burger menu on a phone.](docs/assets/screenshots/NavigationMenuPhone.png)

---

### 3. Interactive Live Feed Explorer (`/feed`)
- Real-time search across global news sources with multi-select filters for categories, languages, and countries, optimized with high-contrast cards in both **Light and Dark Mode**.
- With a keyword, you can search in 14 languages, e.g. German, or in other countries by their main language. Without a keyword, NewsAPI only finds English news by category or from the US ([details](src/Hermes.Api/README.md#supported-searches)).
- Direct **"Save as Newsletter Subscription"** modal enabling users to convert any live search query into a scheduled email digest with custom weekday and time settings.

![Search results in the live feed (demo mode).](docs/assets/screenshots/LiveFeed.png)

![Dialog for saving a search as a newsletter, in the dark design.](docs/assets/screenshots/SaveSearchDark.png)

---

### 4. Personalized News Settings (`/news-settings`)
- Overview of all active and inactive subscription profiles with pagination (10/20/50 items per page), keyword search, category sorting, and dark mode styling.
- Form on its own page for choosing the topics and delivery schedules (weekdays and daily timeslots). It asks before unsaved changes are lost.
- **Delivery history:** below each saved newsletter, its deliveries of the last 90 days: sent (with the time), nothing to send, failed, or running, with the number of failed attempts.
- **Preview:** on request, the subject and the articles that the newsletter would contain if it were sent now, chosen exactly like in the mail. It counts as a live search.

![Empty /news-settings state before the first profile exists.](docs/assets/screenshots/EmptyNewsSettings.png)

![Overview of digest profile cards.](docs/assets/screenshots/NewsCardOverview.png)

![Overview with filters, search, and sort applied.](docs/assets/screenshots/NewsCardOverviewWithFilters.png)

![Create/edit digest profile form.](docs/assets/screenshots/NewsForm.png)

![Profile form filled before save.](docs/assets/screenshots/NewsFormFilledOut.png)

---

### 5. User Profile Settings (`/user-settings`)
- Profile overview displaying account status, email verification badge, theme preferences, and password change form (supporting light and dark modes).

![User settings with verified e-mail.](docs/assets/screenshots/UserSettingsVerifiedMail.png)

![User settings while e-mail is not yet verified.](docs/assets/screenshots/UserSettingsNotVerifiedMail.png)

---

### 6. Email Rendering & Dispatch Pipeline (`Hermes.Notifications`)
- Newsletters are compiled as responsive, modern HTML emails featuring publication headers, categories, summaries, and direct article links.
- Local email delivery is captured and inspectable via MailHog.

![Newsletter with made-up articles (demo mode).](docs/assets/screenshots/NewsletterMail.png)

Sample mail with HTML and plain text: **[`docs/assets/ExampleMail.eml`](docs/assets/ExampleMail.eml)**.

---

## 🚀 Quick Start (Getting Started)

Hermes supports both an **all-in-one local dev runner** (hybrid mode with hot reload) and a **full Docker Compose** deployment.

### Prerequisites
- **[.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0)** (or newer). If several are installed, `global.json` selects version 10, as in the CI build and the Docker images.
- **[Docker Desktop](https://www.docker.com/products/docker-desktop/)**
- An API key from **[NewsAPI.org](https://newsapi.org/)**, or none in [demo mode](#demo-mode-no-api-key-needed)

---

### Option A: Hybrid Dev Runner (Recommended for Development)

The repository includes a single-command dev runner that starts Docker infrastructure (MySQL, Redis, MailHog), applies database migrations, and launches all .NET services with `dotnet watch` hot reload:

**PowerShell (Windows):**
```powershell
./scripts/dev.ps1
```

**Command Prompt / Windows CMD:**
```cmd
scripts\dev.cmd
```

The runner reads the database connection from `src/Hermes.Api/appsettings.Development.json` (`ConnectionStrings:DefaultConnection`), like the API, or from the environment variable `ConnectionStrings__DefaultConnection`. If the migrations fail, it shows the error and does not start the services. Otherwise, the API would fail with errors such as `Unknown column`.

**Useful Runner Commands:**
- `./scripts/dev.ps1 -Status` : Inspect health of all running containers and services.
- `./scripts/dev.ps1 -Stop`   : Stop all local services and background processes.
- `./scripts/dev.ps1 -MigrateOnly` : Start the Docker infrastructure and only apply the database migrations.

---

### Option B: Full Docker Compose Setup

1. **Clone the repository**
   ```bash
   git clone https://github.com/meelinaa/Hermes.git
   cd Hermes
   ```

2. **Configure environment variables**
   ```bash
   cd deploy/docker
   cp .env.example .env
   # Edit .env: fill in the empty secrets and the News API key (or set NEWS_DEMO_MODE=true)
   ```
   The file explains how to create the secrets. If one is missing, the next step stops and names it.

3. **Start everything via Docker**
   ```bash
   docker compose up -d --build
   ```

4. **Open the website:** `http://localhost:7016`

All mails go to MailHog (`http://localhost:8025`). To send real mails, change the settings under "Mails" in `.env`, then run `docker compose up -d`.

---

### Demo mode (no API key needed)

Demo mode lets you try Hermes without an API key. Live searches and newsletters then contain made-up articles that match your search or subscription. The articles are always marked:

- **Live feed:** a notice above the results and a "Demo" label on each article
- **Newsletters:** `[Demo]` in the subject and "Demo" as the category of each article

They have no source, links, or images. Demo mode does not use the news API, so there are no daily limits. The API and the worker log a warning when they start in demo mode.

Demo mode is **off by default**. To turn it on:

- **Option A:** Run these commands, then restart the dev runner:
  ```bash
  dotnet user-secrets set "NewsApi:DemoMode" "true" --project src/Hermes.Api
  dotnet user-secrets set "NewsApi:DemoMode" "true" --project src/Hermes.Worker
  ```
- **Option B:** Set `NEWS_DEMO_MODE=true` in `deploy/docker/.env`, then run `docker compose up -d` in `deploy/docker`.

To turn it off again, repeat the steps with `false` instead of `true`.

---

### Updating from an older version

**Containers:** The Compose projects used to be called `docker`. Now they are called `hermes-dev` (Option A) and `hermes` (Option B). If starting fails because a container name or port is already in use, containers from the older version may still exist. Remove them once by running the matching command in `deploy/docker`. Your data is kept.

```bash
docker compose -p docker -f docker-compose.infra.yml down  # Option A
docker compose -p docker down                              # Option B
```

- Never add `-v`, because it deletes the database.
- Never add `--remove-orphans`, because it deletes the containers of all other projects called `docker`.

After that, start Hermes as usual. Compose may warn that the volume was created for the project `docker`, which is harmless. Containers of Option A and Option B use the same ports, so only run one of them at a time.

**Monitoring:** Option B now also starts Prometheus, Alertmanager, and Grafana, on the ports 9090, 9093, and 3000 of this computer. If one of these ports is already in use, change the first number of the port in `docker-compose.yml`, e.g. `"127.0.0.1:3001:3000"`. See [Monitoring](deploy/docker/monitoring/README.md).

**News settings:** They used to be called `NewsDataIo`, although Hermes uses NewsAPI.org. Now they are called `NewsApi`, e.g. `NewsApi__Key`, and `NEWS_API_KEY` in `.env`. The old names still work, but the new ones take precedence.

**Secrets:** `.env.example` used to contain real values, and anyone can read them in this repository. If you still use them, replace them in your `.env`:

- **JWT key:** Except in development, Hermes no longer starts with a signing key that was published here. After you set a new `JWT_SIGNING_KEY`, old access tokens are no longer valid. The website replaces them automatically, so nobody has to sign in again.
- **Database passwords:** MySQL only reads them from `.env` when it creates the database. To change them later, open the MySQL console in `deploy/docker`:
  ```bash
  docker compose exec hermes-mysql sh -c 'mysql -uroot -p"$MYSQL_ROOT_PASSWORD"'
  ```
  Enter these commands with your new passwords (and your user name, if it is not `hermes_user`), then `exit`:
  ```sql
  ALTER USER 'hermes_user'@'%' IDENTIFIED BY 'new MYSQL_PASSWORD';
  ALTER USER 'root'@'%' IDENTIFIED BY 'new MYSQL_ROOT_PASSWORD';
  ALTER USER 'root'@'localhost' IDENTIFIED BY 'new MYSQL_ROOT_PASSWORD';
  ```
  Finally, enter the same passwords in `.env` and run `docker compose up -d`.

**Website (Option B):** The website now also runs in Docker, at `http://localhost:7016`, and forwards all API requests. Stop your own `dotnet run` of the website before you start Docker, because both use port 7016. If your `.env` still contains `PUBLIC_WEB_BASE_URL=https://localhost:7016`, change it to `http://localhost:7016`, or the links in mails will not work. Remove `PUBLIC_API_BASE_URL` unless your API has its own public address.

**Other frontends:** The Hermes website no longer needs CORS, so the API does not allow any other websites by default. Add your own ones to `Cors:AllowedOrigins`.

**Sign-in:** After the update, everyone has to sign in again once, because the tokens are now in cookies instead of the browser's storage. This only works with the **email address**, because several users can have the same name. API clients must send `email` instead of `nameOrEmail`. If a proxy handles HTTPS for your website, the website must trust it (`ForwardedHeaders__KnownNetworks__0` or `ForwardedHeaders__KnownProxies__0`). Otherwise, these cookies are not marked as `Secure`. `Session:IdleTimeoutDays` is now a setting of the website instead of the app.

**Verification codes:** Always update the API and the worker together, because codes are now stored in a different way. Codes from before the update are no longer valid, but users can request a new one. The setting `Security:HashEmailVerificationCodes` no longer exists.

**Other API clients:**

- A new email address or password now needs `currentPassword`.
- `POST /api/v1/users/{id}/deletions` with `currentPassword` replaces `DELETE /api/v1/users/{id}`.
- `POST /api/v1/users/{userId}/notification-logs` no longer exists.
- If an email address is already in use, the response (**409**) has the type `email-already-exists`. Addresses can have up to 254 characters.
- New accounts and changed addresses are rejected with **400** if mails cannot be sent to the address or would arrive at another one, e.g. `max muster@example.com` or `max@example.com (text)`. Existing accounts can keep their address.
- Requesting a verification code for a verified address returns **409** (`email-already-verified`).
- The API description (OpenAPI) now matches the API. Create clients again that were generated from the old one. For example, it contained wrong status codes, and numbers instead of names such as `"Monday"`.
- Requests can have at most 64 KB (**413** otherwise). `category`, `languages`, `countries`, and `sendOnWeekdays` can have at most as many values as there are (**400** otherwise), and duplicates are removed.

**Mail encryption:** With `Email:EnableSsl`, your mail server must now support encryption. Previously, Hermes sent the password and all mails without it if the server did not offer it.

**Time zones:** Existing accounts keep the time zone of the server (`Newsletter:TimeZoneId`) until their users choose another one in the profile. New accounts get the one of the browser. Update the API and the worker together, because both plan newsletters.

**Forgot password:** Update the API and the worker together. Otherwise the old worker cannot send the mails with the link, and these jobs fail.

**Jobs:** On its first start, the worker corrects a column in Hangfire's tables so that jobs start on time. The database user needs the `ALTER` permission for this.

**Stopping:** MySQL now gets up to one minute to save its data when you stop it. Docker's default can be too short. This applies as soon as Compose recreates the container, e.g. with `docker compose up -d` (Option B) or `./scripts/dev.ps1` (Option A).

**Ports:** MySQL, Redis, MailHog, and Jaeger can now only be reached from your computer, and Option B does not open the Redis port at all. Previously, anyone in the same network could read the mails in MailHog, for example. Only the website can be reached from other computers. It also forwards the API requests.

---

### Upgrading from MySQL 8.0

Skip this section if you have never run Hermes with MySQL 8.0.

Hermes uses MySQL 8.4 because MySQL 8.0 no longer receives updates. MySQL 8.4 converts your existing data the first time it starts. **After that, MySQL 8.0 can no longer open it, so back up your data first.** `./scripts/dev.ps1` also starts the conversion without asking.

1. **Find your data volume.** It is called `hermes_data` (Option A) or `docker_hermes_data` (Option B). If yours has a different name, use that name in the commands below.
   ```bash
   docker volume ls --filter name=hermes_data
   ```

2. **Stop Hermes** and remove its containers, as described in [Updating from an older version](#updating-from-an-older-version).

3. **Back up the volume.** Only continue if the command prints `Backup created`. Otherwise, the volume name is wrong, the backup already exists, or copying failed. In Git Bash, run `export MSYS_NO_PATHCONV=1` first.
   ```bash
   docker run --rm --entrypoint sh -v hermes_data:/from:ro -v hermes_data_backup_mysql80:/to mysql:8.4 -c "test -f /from/ibdata1 && test ! -e /to/ibdata1 && cp -a /from/. /to/ && echo Backup created"
   ```

4. **Start Hermes as usual.** The conversion is finished when the log says `Server upgrade from '800xx' to '804xx' completed`. This took a few seconds with about 400 MB of data. To see the log, run `docker logs hermes-mysql` (Option A) or `docker compose logs hermes-mysql` (Option B).

Once everything works, you can delete the backup with `docker volume rm hermes_data_backup_mysql80`.

**Going back to MySQL 8.0:** Run `./scripts/dev.ps1 -Stop` (Option A) or `docker compose down` in `deploy/docker` (Option B), and set the image in the Compose file back to `mysql:8.0`. Then restore the backup. **This deletes everything added since the upgrade.** Compose may warn that it did not create the volume, which is harmless.
```bash
docker volume rm hermes_data
docker run --rm --entrypoint sh -v hermes_data_backup_mysql80:/from:ro -v hermes_data:/to mysql:8.4 -c "test -f /from/ibdata1 && test ! -e /to/ibdata1 && cp -a /from/. /to/ && echo Backup restored"
```

---

### Service URLs & Dashboards

| Service | URL | Description |
|---|---|---|
| **Website** | `https://localhost:7016` (Option A) or `http://localhost:7016` (Option B) | Blazor WASM app. It also forwards requests to `/api/…` to the API |
| **Backend REST API** | `http://localhost:5165` | Direct access for tools like Postman, only from this computer in Option B |
| **API description (OpenAPI)** | `http://localhost:5165/openapi/v1.json` | For import into tools like Postman. Only in development (Option A), otherwise see `OpenApi__MapInProduction`. [`docs/api/openapi.json`](docs/api/openapi.json) contains the same description. |
| **Hangfire dashboard** | `http://localhost:5165/hangfire` | Jobs of the API and the worker: scheduled, running, failed, and recurring. In development (Option A) only from this computer, otherwise only with `HangfireDashboard__Password` |
| **MailHog Inbox** | `http://localhost:8025` | Local SMTP Email Viewer |
| **Grafana** | `http://localhost:3000` (Option B) | Dashboard with newsletters, mails, API, and services (see [Monitoring](deploy/docker/monitoring/README.md)) |
| **Prometheus** | `http://localhost:9090` (Option B) | Metrics of the API and the worker, and the active alerts at `/alerts` |
| **Alertmanager** | `http://localhost:9093` (Option B) | Sends alerts as mails (to MailHog), and silences them |
| **Jaeger** | `http://localhost:16686` | Traces of requests and jobs |
| **MySQL Database** | `localhost:3308` | Database: `hermes` |
| **Redis Cache** | `localhost:6379` (Option A only) | Shared rate limits of the workers |

---

## ⚙️ Configuration & Environment Variables

Hermes can be configured via environment variables, `.env` files, or `appsettings.json`. The API and the worker check their settings and do not start with invalid values.

| Key / Environment Variable | Type | Default | Required | Description |
|---|---|---|---|---|
| `ConnectionStrings__DefaultConnection` | String | `""` | **[Required]** | MySQL connection string for application and Hangfire storage. |
| `ConnectionStrings__Redis` | String | `"localhost:6379"` | **Worker only** | Address of Redis, which limits all workers together to five mails and five news searches per second. Without Redis, each worker applies these limits on its own and logs a warning. |
| `Jwt__SigningKey` | String | `""` | **[Required]** | Secret (min. 32 characters) for signing access tokens. Only the API needs it. Anyone who knows it can log in as any user. |
| `Unsubscribe__SigningKey` | String | `""` | **[Required]** | Secret (min. 32 characters) for signing the unsubscribe links in newsletters. It also protects the verification codes and the links for a new password in the database, and encrypts the secrets of authenticator apps. **Must be identical for the API and the worker.** Changing it breaks the links and codes in mails that were already sent, and users with two-factor sign-in then have to sign in with a recovery code and set up their app again. |
| `HermesSite__ApiBaseUrl` | URL | `"http://localhost:5165"` | **[Required in production]** | Public address for the unsubscribe link: either the website, because it forwards API requests, or the API itself. Must be `https`, except on localhost (RFC 8058). |
| `HermesSite__PublicBaseUrl` | URL | `"https://localhost:7016"` | **[Required in production]** | Public address of the website, used for the links to the settings and to set a new password. |
| `HermesSite__SupportEmail` | Email | `"support@example.com"` | **[Required in production]** | Contact address in verification mails, mails with a link for a new password, and on the unsubscribe page. Set **the same value for the API and the worker**. |
| `NewsApi__Key` | String | `""` | **[Required]**, except in demo mode | API key from NewsAPI.org. Without it, the worker does not start, and live searches show an error message. |
| `NewsApi__DemoMode` | Boolean | `false` | Optional | Uses made-up articles instead of real news (see [Demo mode](#demo-mode-no-api-key-needed)). Use **the same value for the API and the worker**. |
| `NewsApi__MaxDailyRequests` | Integer | `100` | Optional | Maximum number of requests to the news API per day (UTC). Newsletters and live searches share this limit, so use **the same value for the API and the worker**. |
| `NewsApi__MaxDailyPreviewRequests` | Integer | `30` | Optional | API only: how many of these requests all live searches together may use. The rest is reserved for newsletters. `0` turns off new live searches. |
| `NewsApi__MaxDailyPreviewRequestsPerUser` | Integer | `10` | Optional | API only: how many requests one user may use for live searches per day. |
| `NewsApi__PreviewCacheMinutes` | Integer | `10` | Optional | API only: how long the result of a live search is reused when the search is repeated. Reused results do not count. `0` turns this off. |
| `HttpResilience__TotalRequestTimeoutSeconds` | Integer | API: `20`, worker: `30` | Optional | Longest wait for the news API in seconds, including retries. Use **at most 25 for the API**, which cancels its own requests after 30 seconds. Otherwise, live searches return a general timeout error (504) instead of their own message. |
| `Newsletter__TimeZoneId` | String | `"Europe/Berlin"` | Optional | Time zone (IANA name) for users who have not chosen their own: for their send times and for the date and greeting in their mails. Use **the same value for the API and the worker**. They do not start if the name is unknown. |
| `Email__Host` | String | `"localhost"` | Optional | Address of the mail server (`localhost` for MailHog). The worker sends all mails. |
| `Email__Port` | Integer | `1025` | Optional | Port of the mail server (`1025` for MailHog). |
| `Email__EnableSsl` | Boolean | `false` | **[Required in production]** | `true`: the connection must be encrypted, from the start for port 465 and with STARTTLS for all other ports. If the server does not support this, sending fails. `false`: the password and all mails are sent without encryption, so the worker logs a warning if there is a user name. |
| `Email__Username`, `Email__Password` | String | `""` | Optional | Account on the mail server. MailHog does not need one. |
| `Email__TimeoutSeconds` | Integer | `20` | Optional | Longest wait for each response of the mail server when connecting and signing in (1 to 60 seconds). The transfer of a mail has its own limit of two minutes, because some servers check the whole mail before they respond. |
| `Email__RetryDelaySeconds` | Number | `2` | Optional | Wait before the first of three more attempts after a temporary problem (0 to 10 seconds). It doubles with each further attempt. |
| `Email__DefaultFromAddress` | Email | `"hermes@example.com"` | **[Required in production]** | Sender of all mails. Your mail server must be allowed to send mails for this domain. |
| `Email__DefaultReplyToAddress` | Email | `"noreply@example.com"` | **[Required in production]** | Where replies to mails go. |
| `OpenApi__MapInProduction` | Boolean | `false` | Optional | Also offers the API description outside of development. This requires `OpenApi__DocumentationApiKey`, otherwise the API does not start. |
| `OpenApi__DocumentationApiKey` | String | `""` | Required with `OpenApi__MapInProduction` | Secret key for the API description. Clients must send it in the `X-Hermes-Documentation-Key` header. |
| `HangfireDashboard__Password` | String | `""` | Optional | API only: turns on the Hangfire dashboard at `/hangfire` outside of development. The browser asks for the user name and this password. At least 16 characters, e.g. from `openssl rand -base64 24`. Use HTTPS in production, because the browser sends the password with every request. |
| `HangfireDashboard__UserName` | String | `"admin"` | Optional | User name for the Hangfire dashboard. |
| `HangfireDashboard__ReadOnly` | Boolean | `false` | Optional | The dashboard only shows the jobs. Nobody can start, delete, or repeat them there, e.g. in a demo. |
| `ApiBaseUrl` | URL | `"http://localhost:5165"` | **Website only** | Where the website reaches the API. Browsers do not need this address. The website does not start if it is invalid. |
| `Session__IdleTimeoutDays` | Integer | `7` | Optional | Website only: after this many days without any activity, users have to sign in again (1 to 365). |
| `ForwardedHeaders__KnownNetworks__0` | CIDR | none | Optional | Network of a proxy in front of the API or website, e.g. one that handles HTTPS. Only its information about the visitor's address and HTTPS is trusted. Use `ForwardedHeaders__KnownProxies__0` for single IP addresses. **Never trust networks from which visitors connect directly**, or they could bypass the rate limits. |
| `Cors__AllowedOrigins__0` | URL | none | Optional | API only: address of another website that may use the API, e.g. `https://app.example.com`. The Hermes website does not need this. |
| `Pagination__DefaultPageSize` | Integer | `20` | Optional | Default page size for paginated API responses. |
| `OpenTelemetry__Enabled`, `OpenTelemetry__OtlpEndpoint` | Boolean, URL | `false`, none | Optional | API and worker: send traces and metrics with OTLP, e.g. to Jaeger (`http://hermes-jaeger:4317`). `OpenTelemetry__Protocol` is `grpc` (default) or `http`. |
| `OpenTelemetry__MetricsEndpoint` | URL | none | Optional | API and worker: full address for the metrics, with OTLP over HTTP, e.g. `http://hermes-prometheus:9090/api/v1/otlp/v1/metrics`. Without it, the metrics go to `OpenTelemetry__OtlpEndpoint` as well. |
| `Serilog__WriteTo__0__Name`, `Serilog__WriteTo__0__Args__formatter` | String | none | Optional | API and worker: replace the text in the console. For JSON with all properties, use `Console` and `Serilog.Formatting.Compact.RenderedCompactJsonFormatter, Serilog.Formatting.Compact`. |

### Local Secrets Setup (.NET User Secrets)
Run these commands in Bash. On Windows, use Git Bash, which includes `openssl`.

```bash
dotnet user-secrets set "Jwt:SigningKey" "$(openssl rand -base64 48)" --project src/Hermes.Api

# The API and the worker need the same value.
UNSUBSCRIBE_KEY="$(openssl rand -base64 48)"
dotnet user-secrets set "Unsubscribe:SigningKey" "$UNSUBSCRIBE_KEY" --project src/Hermes.Api
dotnet user-secrets set "Unsubscribe:SigningKey" "$UNSUBSCRIBE_KEY" --project src/Hermes.Worker

dotnet user-secrets set "NewsApi:Key" "your_news_api_key_here" --project src/Hermes.Api
dotnet user-secrets set "NewsApi:Key" "your_news_api_key_here" --project src/Hermes.Worker
```

---

## 🧪 Testing & Quality Assurance

The solution includes comprehensive unit and integration test suites covering the domain, application services, controllers, and Blazor UI components.

```bash
# Run all unit and integration tests across backend and frontend
dotnet test tests/Hermes.UnitTests/Hermes.UnitTests.csproj
dotnet test tests/Hermes.WebFrontend.Client.Tests/Hermes.WebFrontend.Client.Tests.csproj
dotnet test tests/Hermes.IntegrationTests/Hermes.IntegrationTests.csproj

# Run the browser tests (require Docker and Microsoft Edge)
dotnet test tests/Hermes.BrowserTests/Hermes.BrowserTests.csproj

# Run the JavaScript tests (requires Node.js 22 or newer)
node --test "tests/Hermes.WebFrontend.JsTests/*.test.mjs"
```

**Test Suite Coverage (2,279 Tests Total):**
- **Backend Unit & Architecture Tests (`Hermes.UnitTests`):** 1,215 automated tests covering domain validation, user authentication, JWT lifecycle, newsletter scheduler logic, News API URL construction, metrics, the documentation of the API (compared with the real endpoints), the monitoring settings, and automated Hexagonal Architecture dependency boundaries (NetArchTest).
- **Frontend Tests (`Hermes.WebFrontend.Client.Tests`):** 577 tests validating Blazor WASM UI components (bUnit), authentication services, ViewModels, and the pages served by the web host.
- **Integration Tests (`Hermes.IntegrationTests`):** 412 end-to-end API, worker, database, email, monitoring, and load tests using [Testcontainers](https://dotnet.testcontainers.org/) for automated ephemeral MySQL, Redis, MailHog, and Prometheus test instances. The monitoring tests check that every metric of the alerts and the dashboard arrives in Prometheus.
- **Browser Tests (`Hermes.BrowserTests`):** 54 tests of the most important steps in a real browser: registering, signing in and out, setting a new password with the link from a mail, changing the time zone, the deliveries and the preview of a newsletter, using several tabs, opening links, recovering from failures and crashes, verifying and changing the email address, managing newsletters, unsaved changes, deleting the account, using forms, dialogs, and all pages with the keyboard, messages, page titles, small screens, browsers in another language, errors while loading, and unknown addresses. [axe](https://github.com/dequelabs/axe-core) also checks all pages in both designs, including most dialogs, with its rules for WCAG 2.2 (levels A and AA) and best practices, and the WCAG rules for both mails. Automatic checks only find some of the problems. [Playwright](https://playwright.dev/dotnet/) controls the installed Microsoft Edge. The API, the website, and MySQL (in a container) are real as well.
- **JavaScript Tests (`Hermes.WebFrontend.JsTests`):** 21 tests for the service worker, its registration, the offline page, the check for changes in other tabs, restarting the app, and the design tokens (no colors outside `swiss-tokens.css`).

**Load tests:** `LoadTests` in the integration tests run with the real API and MySQL. 50 users load their newsletters 40 times each at the same time (2,000 requests), and the scheduler queues 2,000 newsletters that are due in the same minute. Measured on a developer laptop: about 2,500 requests per second with a median of 16 ms, p95 29 ms, and p99 55 ms, without errors, and 2,000 newsletters queued in 170 ms, each exactly once. Each run writes these values to its output. The limits are generous (p95 below 2 s, the scheduler below 30 s), so other work on the computer does not make them fail; they find large slowdowns, such as one query per newsletter. Run only them with `dotnet test tests/Hermes.IntegrationTests --filter Category=Load --logger "console;verbosity=detailed"`.

**Code coverage:** The CI measures the frontend, unit, and integration tests together. They must cover at least **95% of the lines and 86% of the branches**, or the build fails. Currently, it is 97.0% and 89.1%. Migrations and generated code do not count (see `Directory.Build.props`). Each run shows a summary, and the artifact `code-coverage` contains the complete report.

**Mutation tests:** [Stryker.NET](https://stryker-mutator.io/docs/stryker-net/introduction/) changes the code in many places, e.g. it removes statements or replaces `<` with `<=`, and checks whether a unit test notices it. The tests notice 94% of these changes in `Hermes.Domain`, 92% in `Hermes.Application`, and 99% in the validators of `Hermes.Api`. Most of the others only affect log messages, error texts, or default values, or have no effect. The run fails below 85%. The results are in the folder `StrykerOutput`. On GitHub, you can start the workflow "Mutation Tests" as soon as it is in the default branch.

```bash
dotnet tool restore
cd tests/Hermes.UnitTests
dotnet stryker --project Hermes.Domain.csproj
dotnet stryker --project Hermes.Application.csproj
dotnet stryker --project Hermes.Api.csproj --mutate "**/Validators/**"
```

The CI build also fails if there are compiler warnings or packages with known vulnerabilities. Dependabot is turned off on purpose: new versions of packages (`Directory.Packages.props`) and GitHub Actions are entered by hand. So they are not forgotten, the workflow **Update Check** lists newer NuGet packages every Monday in the summary of its run, and marks new major versions. It changes nothing. Locally, `dotnet list Hermes.sln package --outdated` shows the same. Each action is pinned to a commit, with its version in a comment. Warnings include all security and reliability rules of .NET, and results that depend on the language of the server or the browser (see `src/.editorconfig`). The tests do not have to follow these additional rules.

**Docker images:** After a push, e.g. to `main`, the CI publishes the images of the API and the worker in the GitHub Container Registry. Each of them contains a list of all its packages (SBOM). It shows whether a new vulnerability affects an image:

```bash
docker buildx imagetools inspect ghcr.io/<owner>/<repository>-api:latest --format '{{ range .SBOM.SPDX.packages }}{{ .name }} {{ .versionInfo }}{{ println }}{{ end }}'
```

The images are **signed**: the CI attests where and how each one was built (SLSA build provenance, signed with a short-lived certificate from Sigstore, without a key that could leak). Before deploying an image, check that it was built by this repository:

```bash
gh attestation verify oci://ghcr.io/<owner>/<repository>-api:latest --owner <owner>
```

---

## 📄 License

This project is licensed under the MIT License — see the [LICENSE](LICENSE) file for details.

<div align="center">
  <img width="100%" alt="Hermes Banner" src="https://github.com/user-attachments/assets/f29cfdb8-0b8b-4607-9979-e94c57d7fbb5" />

  # Hermes
  
  **Personalized news digests by email: your topics, your schedule.**

  [![Build Status](https://github.com/meelinaa/Hermes/actions/workflows/ci-cd.yml/badge.svg)](https://github.com/meelinaa/Hermes/actions/workflows/ci-cd.yml)
  ![.NET 10](https://img.shields.io/badge/.NET-10.0-512BD4?logo=dotnet)
  ![Blazor](https://img.shields.io/badge/Blazor-WASM-512BD4?logo=blazor)
  ![MySQL](https://img.shields.io/badge/MySQL-8.4-4479A1?logo=mysql&logoColor=white)
  ![Docker](https://img.shields.io/badge/Docker-Compose-2496ED?logo=docker&logoColor=white)
  ![License](https://img.shields.io/badge/License-MIT-green.svg)
</div>

<br />

> **New here?** [Hermes in 5 minutes](QUICKSTART.md) gets it running and shows where to read on.

Hermes sends personalized news digests by email. In a **Blazor web app**, you choose **which** news you care about (keywords, categories, languages, countries) and **when** you want to receive them (weekdays and several times a day, in your own time zone).

A **background worker** fetches matching articles from *NewsAPI.org* at those times, renders an HTML email with a plain-text version, and sends it via SMTP.

<p align="center">
  <img width="85%" alt="Hermes home page with one poster for each newsletter." src="docs/assets/screenshots/HomePage.png" />
</p>

---

## Highlights

- **Hexagonal architecture that the build enforces.** `Hermes.Domain` and `Hermes.Application` reference no frameworks. Architecture tests check the layer rules, an exact list of project references, and code conventions ([ADR-001](docs/adr/ADR-001-hexagonal-architecture-ports-adapters.md)).
- **No newsletter is sent twice.** Several workers can run at the same time:
  - a unique index reserves each delivery slot;
  - leases end deliveries that stopped;
  - each slot gets at most three attempts ([ADR-002](docs/adr/ADR-002-two-phase-slot-reservation-and-leasing.md)).
- **No tokens in the browser.** The website keeps the access and refresh tokens in HttpOnly cookies (Backend for Frontend). Refresh tokens rotate, and reusing an old one ends the session ([ADR-004](docs/adr/ADR-004-session-cookies-backend-for-frontend.md)).
- **Optional two-factor sign-in** with any authenticator app (TOTP, RFC 6238). The secret is stored encrypted, and recovery codes help if the phone is lost ([ADR-005](docs/adr/ADR-005-two-factor-sign-in.md)).
- **Expected errors are results.** Use cases return `Result` objects, and the API turns them into problem details (RFC 9457, formerly RFC 7807) ([ADR-003](docs/adr/ADR-003-functional-result-pattern-vs-exceptions.md)).
- **Reliable background work:**
  - a transactional outbox;
  - Hangfire jobs that retry only temporary errors;
  - time zones and daylight saving time handled in the domain;
  - rate limits that all workers share in Redis.
- **Observable.** Structured logs with correlation IDs, OpenTelemetry traces from a request into the background job it started, Prometheus alerts by mail, and a Grafana dashboard.
- **Tested in depth.** 2,423 tests:
  - unit and component tests;
  - integration tests against real MySQL, Redis, MailHog, and Prometheus containers;
  - browser tests in Microsoft Edge with accessibility checks.

  Mutation tests check how good the tests are, and the CI fails below 95% line and 86% branch coverage.
- **Secure supply chain.** Central package versions, a check for known vulnerabilities, GitHub Actions pinned to commits, and signed images with a list of their packages (SBOM).

---

## Tech Stack

| Area | Technologies |
|---|---|
| Backend | .NET 10, ASP.NET Core, EF Core 10, FluentValidation, FluentResults, BCrypt |
| Data and jobs | MySQL 8.4, Hangfire, Redis |
| Frontend | Blazor (interactive WebAssembly), an ASP.NET Core website with YARP, own design tokens without a CSS framework |
| Mail | MailKit, HTML templates with a plain-text version |
| Observability | Serilog, OpenTelemetry, Prometheus, Alertmanager, Grafana, Jaeger |
| Tests | xUnit, Moq, bUnit, Testcontainers, Playwright, axe, NetArchTest, Stryker.NET |
| Delivery | Docker, Docker Compose, GitHub Actions, GitHub Container Registry |

---

## Features at a Glance

- **Live Feed (`/feed`):** Starts with the latest news. Search with filters for categories, languages, and countries, and save any search as a newsletter.
- **Newsletters (`/news-settings`):** Up to ten newsletters per account, each with its own topics, weekdays, and several delivery times per day, in your own time zone. Each one shows a preview and its deliveries of the last 90 days.
- **Accounts:**
  - sign-in with short-lived JWTs and refresh token rotation;
  - BCrypt password hashing;
  - email verification with six-digit codes;
  - a link by mail to set a new password;
  - optional two-factor sign-in with an authenticator app and recovery codes.
- **Email Digests:** HTML emails with a plain-text version, links to the articles, and one-click unsubscribing (RFC 8058).
- **Swiss Poster Design System:** Own design tokens without a CSS framework, light and dark mode, and accessibility checks of all pages.
- **Two languages:** The web app is available in German and English. The button with the flag changes the language. The mails are in German.
- **Operations:** Structured Serilog logging, correlation IDs, OpenTelemetry traces and metrics, a Grafana dashboard, and alerts by mail (Prometheus and Alertmanager). Every delivery is logged, and users see these logs as the delivery history of each newsletter.
- **Demo Mode:** Try everything without a NewsAPI key, with made-up articles that are clearly marked.

---

## Architecture & Design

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
- **Dynamic News Provider Integration:** The news client chooses the NewsAPI endpoint that supports the filters: `/v2/top-headlines` for English news by category or from the US, and `/v2/everything` for keywords in 14 languages and the latest German news. Live searches and newsletters use the same query, so a newsletter contains what the live search shows (see [supported searches](src/Hermes.Api/README.md#supported-searches)).
- **Blazor WebAssembly App Behind Its Own Website:** The app runs in the browser and uses an MVVM pattern. Its website (Backend for Frontend) forwards all requests to the REST API and keeps the tokens in cookies that scripts cannot read.
- **Built-in Observability:** Default integration of structured logging (Serilog), correlation IDs, health checks (`/health/live`, `/health/ready`), and OpenTelemetry. The API and the worker report what they do (e.g. sent, skipped, and failed newsletters) to Prometheus. Grafana shows it, and Alertmanager sends alerts by mail (see [Monitoring](deploy/docker/monitoring/README.md)).

### Architecture Decision Records

| ADR | Decision |
|---|---|
| [ADR-001](docs/adr/ADR-001-hexagonal-architecture-ports-adapters.md) | Hexagonal architecture (ports and adapters), enforced by architecture tests |
| [ADR-002](docs/adr/ADR-002-two-phase-slot-reservation-and-leasing.md) | Each delivery slot is reserved once in MySQL, with leases, instead of distributed locks |
| [ADR-003](docs/adr/ADR-003-functional-result-pattern-vs-exceptions.md) | Results for expected errors, exceptions for unexpected ones |
| [ADR-004](docs/adr/ADR-004-session-cookies-backend-for-frontend.md) | Session cookies on the website (Backend for Frontend) instead of tokens in the browser |
| [ADR-005](docs/adr/ADR-005-two-factor-sign-in.md) | Two-factor sign-in with authenticator apps |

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
│   └── assets/                   Screenshots and sample artifacts used by the READMEs
├── scripts/                      Developer tooling (dev.ps1 / dev.cmd all-in-one runner)
├── .config/                      Tools (Stryker.NET, ReportGenerator)
├── .github/workflows/            CI/CD pipeline and mutation tests
├── Directory.Build.props         Settings of all projects (target framework, nullable, analyzers, code coverage)
├── Directory.Build.targets       Keeps local development settings out of published apps
├── Directory.Packages.props      Versions of all NuGet packages
├── global.json                   Version of the .NET SDK
├── Hermes.sln / Hermes.slnx      Solution files with the same projects, in the folders src and tests (SolutionFileTests check this)
├── QUICKSTART.md                 Getting started in five minutes
└── README.md
```

### Hexagon Conventions

```text
Hermes.Contracts/         Constants that the API, the domain, and the app share (no dependencies, also loaded by the browser)
Hermes.Domain/            Entities/ ValueObjects/ Events/ Exceptions/ Enums/ Services/ (pure domain logic, no packages)
Hermes.Application/
├── Ports/Inbound/        Auth/ Users/ Newsletter/ Mails/ Events/ Jobs/ - use cases, called by driving adapters (controllers, Hangfire jobs)
├── Ports/Outbound/       Persistence/ Messaging/ Notifications/ Security/ External/ - implemented by adapters
├── Services/             Use cases implementing the inbound ports
├── Errors/               Auth/ Users/ Newsletter/ News/ - expected errors, returned as results
└── DependencyInjection   AddHermesInteractiveUseCases() / AddHermesBackgroundUseCases()
Hermes.Infrastructure/
├── Adapters/Outbound/    Persistence/ (EF Core, Outbox, Repositories) Messaging/ (Hangfire, events) External/ Security/ RateLimiting/
└── DependencyInjection   AddHermesPersistence() / AddHermesSecurityAdapters() / AddHermesHangfireJobAdapters() / AddHermesNewsApiClient()
Hermes.Notifications/
├── Adapters/Outbound/    Email/ (SMTP) Rendering/ (HTML templates, plain text)
└── DependencyInjection   AddHermesNotifications()
Hermes.Api / Hermes.Worker  Driving adapters + composition roots; they only call inbound ports and compose modules
```

These rules are enforced by `tests/Hermes.UnitTests/Architecture` (NetArchTest + DI composition checks).

- The core has no framework dependencies.
- Controllers only use inbound ports, and inbound ports are implemented only by Application use cases.
- Hosts do not reference each other.
- Only the job adapter, the filters of the worker, and the setup of both hosts use Hangfire.
- Repositories are internal, so other projects can only use their ports. Each repository implements exactly one small port, e.g. `IUserStore` or `IUserVerificationStore`, so each use case only depends on what it needs.
- The website and the app never reference the backend. They only share `Hermes.Contracts` with it, so limits, problem types, and page paths are defined once.

### Project Structure
- **`Hermes.Contracts`:** Constants that the API, the domain, and the app must agree on: limits of inputs (`UserLimitConstants`, `NewsletterSubscriptionLimitConstants`), problem types (`HermesProblemTypeConstants`), and paths of pages (`WebsitePathConstants`). It has no dependencies, so the browser can load it.
- **`Hermes.Domain`:** Core business entities (`User`, `NewsletterSubscription`, `NotificationLog`), value objects (`UserId`, `NewsletterId`, `Email`, `ScheduleWindow`), domain events, and domain services such as the time-zone-aware schedule and TOTP.
- **`Hermes.Application`:** Use cases, service contracts (inbound/outbound ports), DTOs, and scheduling orchestration.
- **`Hermes.Infrastructure`:** Persistence adapters (EF Core MySQL `HermesDbContext`, repositories, outbox), the NewsAPI.org client, the Hangfire job adapters, and the security adapters (BCrypt, JWT, HMAC, AES-GCM).
- **`Hermes.Api`:** REST API endpoints, authorization policies, FluentValidation, rate limiting, and OpenAPI specifications.
- **`Hermes.Worker`:** Background host managing Hangfire queues, recurring jobs, and automated digest dispatching.
- **`Hermes.Notifications`:** Emails as HTML and plain text (`NewsletterRenderer`, `VerificationRenderer`) and SMTP delivery (`SmtpEmailClient`) as outbound adapters.
- **`Hermes.WebFrontend`:** The website. It serves the app, keeps the session in HttpOnly cookies, and forwards `/api/…` to the API.
- **`Hermes.WebFrontend.Client`:** The Blazor WebAssembly app with its MVVM view models and the Swiss Poster design system.

---

## Implementation Breakdown & Walkthrough

> [!TIP]
> **Light and Dark Mode:** All pages (sign-in, home, live feed, newsletters, and profile) use the **Swiss Poster Design System**. The `ThemeToggle` in the navigation switches between light and dark mode. Your choice is saved in the browser, and the default follows the system setting.
>
> **German and English:** The flag next to it shows the current language, and a click changes to the other one. The default follows the language of the browser.

### 1. Authentication & User Management
- **Registration & Login:** Short-lived JWT access tokens and opaque refresh tokens that rotate on each use. The website keeps the tokens in cookies that no script can read ([ADR-004](docs/adr/ADR-004-session-cookies-backend-for-frontend.md)).
- **Email Verification:** Six-digit security codes with automated verification emails. To prevent spam, these emails are limited per user and per address (at least 60 seconds apart, at most 10 in 24 hours).
- **Forgot Password (`/forgot-password`):** Sends a link to set a new password.
  - The link works once, for 60 minutes, and only from the newest mail.
  - The page gives the same answer for every address, so nobody learns which ones have an account.
  - The secret is behind `#` in the link, so it never reaches a server log, and the page removes it from the address bar.
  - A new password ends the sessions on all devices, and the address counts as verified, because the link arrived there.
  - These mails have their own limits (at least 60 seconds apart, at most 10 in 24 hours).
- **Two-Factor Sign-In:** Optional, in the profile. It works with any authenticator app (TOTP, RFC 6238), e.g. Google Authenticator, Microsoft Authenticator, or 1Password.
  - The profile shows a QR code and the key for typing it in, and the first code turns it on. From then on, the login page asks for a code after the password was right.
  - Each code works once, also if two sign-ins use it at the same moment.
  - After 5 wrong codes in a row, codes are not checked for 15 minutes.
  - 10 recovery codes, each working once, help if the phone is lost; the profile can replace them.
  - The secret is stored encrypted (AES-GCM) and only works for its user. The recovery codes are stored only as hashes.
  - If `Unsubscribe__SigningKey` changes, the codes of the apps stop working, but the recovery codes still work.
- **Sign-Out:** The button is next to the title of the profile page and ends the session on this device only. The same page can also end the sessions on all devices.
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

![Hermes home in English.](docs/assets/screenshots/HomePageEnglish.png)

![Hermes home on a phone.](docs/assets/screenshots/HomePagePhone.png)

![The open burger menu on a phone.](docs/assets/screenshots/NavigationMenuPhone.png)

---

### 3. Live Feed (`/feed`)
- The page opens with the **latest news**, without any filter. All users share them for an hour, so they do not use up anybody's own searches.
- Search the news with multi-select filters for categories, languages, and countries. The results are high-contrast cards in light and dark mode. If an article has no image, or its website does not let others show it, a drawing in the colors of the design replaces it.
- With a keyword, you can search in 14 languages, e.g. German, or in other countries by their main language. Without a keyword, there are only the latest German or English news, and English news by category or from the US ([details](src/Hermes.Api/README.md#supported-searches)).
- A **"Save as Newsletter Subscription"** dialog turns the current search into a newsletter with weekdays and delivery times.

![Real search results in the live feed: the keyword "News", in German, with the category Lifestyle.](docs/assets/screenshots/LiveFeed.png)

*The articles are real results. Only their photos have been replaced in this screenshot, because press photos are protected by copyright: [piggy bank](https://commons.wikimedia.org/wiki/File:Golden_piggy_bank.jpg), [cemetery](https://commons.wikimedia.org/wiki/File:Autumn_landscape,_Homewood_Cemetery,_2021-11-06,_03.jpg), and [lasagne](https://commons.wikimedia.org/wiki/File:Lasagnes_de_courgettes_grill%C3%A9es.jpg), all free to use (CC0) from Wikimedia Commons.*

![Dialog for saving a search as a newsletter, in the dark design.](docs/assets/screenshots/SaveSearchDark.png)

---

### 4. Newsletter Settings (`/news-settings`)
- Overview of all active and inactive newsletters with pagination (10/20/50 items per page), keyword search, and sorting.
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
- Profile overview with the account status, a badge for the verified email address, the time zone, two-factor sign-in, and forms for a new email address or password.

![User settings with verified e-mail.](docs/assets/screenshots/UserSettingsVerifiedMail.png)

![User settings while e-mail is not yet verified.](docs/assets/screenshots/UserSettingsNotVerifiedMail.png)

---

### 6. Email Rendering & Dispatch Pipeline (`Hermes.Notifications`)
- Newsletters are HTML emails with a header, the articles with their source, a short summary, and a link, plus a plain-text version.
- Locally, MailHog catches all mails and shows them in its web UI.

![Newsletter with real articles for the same search as in the live feed.](docs/assets/screenshots/NewsletterMail.png)

*Here, too, the free photos from the screenshot of the live feed replace those of the articles.*

Sample mail with HTML and plain text: **[`docs/assets/ExampleMail.eml`](docs/assets/ExampleMail.eml)**.

---

## Quick Start (Getting Started)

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

## Configuration & Environment Variables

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
| `NewsApi__LatestNewsCacheMinutes` | Integer | `60` | Optional | API only: how long the latest news of the live feed are reused for all users. They only count towards the limit of all live searches, not towards the one of a user. `0` turns reusing off. |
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

## Testing & Quality Assurance

The solution has unit, component, integration, and browser tests for the domain, the use cases, the API, the worker, and the Blazor app.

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

**Test suites (2,423 tests in the last full run):**
- **Backend Unit & Architecture Tests (`Hermes.UnitTests`):** 1,297 tests. They cover domain validation, user authentication, the JWT lifecycle, the newsletter scheduler, NewsAPI URL construction, metrics, the documentation of the API (compared with the real endpoints), the monitoring settings, and the boundaries of the hexagonal architecture (NetArchTest).
- **Frontend Tests (`Hermes.WebFrontend.Client.Tests`):** 619 tests of the Blazor WASM UI components (bUnit), authentication services, ViewModels, and the pages served by the web host.
- **Integration Tests (`Hermes.IntegrationTests`):** 417 tests of the API, the worker, the database, mails, monitoring, and load. They use [Testcontainers](https://dotnet.testcontainers.org/) for short-lived MySQL, Redis, MailHog, and Prometheus instances. The monitoring tests check that every metric of the alerts and the dashboard arrives in Prometheus.
- **Browser Tests (`Hermes.BrowserTests`):** 63 tests of the most important steps in a real browser, for example:
  - registering, signing in and out, and setting a new password with the link from a mail;
  - managing newsletters, their deliveries, their preview, and unsaved changes;
  - changing the time zone, verifying and changing the email address, and deleting the account;
  - using several tabs, all pages with the keyboard, small screens, changing the language, and browsers in another language;
  - recovering from errors, crashes, and unknown addresses.

  [axe](https://github.com/dequelabs/axe-core) also checks all pages in both designs, including most dialogs, with its rules for WCAG 2.2 (levels A and AA) and best practices, and the WCAG rules for both mails. Automatic checks only find some of the problems.

  [Playwright](https://playwright.dev/dotnet/) controls the installed Microsoft Edge. The API, the website, and MySQL (in a container) are real as well.
- **JavaScript Tests (`Hermes.WebFrontend.JsTests`):** 27 tests for the service worker, its registration, the offline page, the check for changes in other tabs, restarting the app, the design tokens (no colors outside `swiss-tokens.css`), and the languages (every text exists in German and English).

**Load tests:** `LoadTests` in the integration tests run with the real API and MySQL.
- 50 users load their newsletters 40 times each at the same time (2,000 requests). The scheduler queues 2,000 newsletters that are due in the same minute.
- Measured on a developer laptop: about 2,500 requests per second with a median of 16 ms, p95 29 ms, and p99 55 ms, without errors. The 2,000 newsletters were queued in 170 ms, each exactly once.
- Each run writes these values to its output.
- The limits are generous (p95 below 2 s, the scheduler below 30 s), so other work on the computer does not make them fail. They find large slowdowns, such as one query per newsletter.

Run only them with `dotnet test tests/Hermes.IntegrationTests --filter Category=Load --logger "console;verbosity=detailed"`.

**Code coverage:** The CI measures the frontend, unit, and integration tests together. They must cover at least **95% of the lines and 86% of the branches**, or the build fails. Currently, it is 97.0% and 89.1%. Migrations and generated code do not count (see `Directory.Build.props`). Each run shows a summary, and the artifact `code-coverage` contains the complete report.

**Mutation tests:** [Stryker.NET](https://stryker-mutator.io/docs/stryker-net/introduction/) changes the code in many places, e.g. it removes statements or replaces `<` with `<=`, and checks whether a unit test notices it.
- The tests notice 94% of these changes in `Hermes.Domain`, 92% in `Hermes.Application`, and 99% in the validators of `Hermes.Api`.
- Most of the others only affect log messages, error texts, or default values, or have no effect.
- The run fails below 85%. The results are in the folder `StrykerOutput`.
- On GitHub, you can start the workflow "Mutation Tests" as soon as it is in the default branch.

```bash
dotnet tool restore
cd tests/Hermes.UnitTests
dotnet stryker --project Hermes.Domain.csproj
dotnet stryker --project Hermes.Application.csproj
dotnet stryker --project Hermes.Api.csproj --mutate "**/Validators/**"
```

**Build checks:** The CI build also fails if there are compiler warnings or packages with known vulnerabilities. Warnings include all security and reliability rules of .NET, and results that depend on the language of the server or the browser (see `src/.editorconfig`). The tests do not have to follow these additional rules.

**Updates:** Dependabot is turned off on purpose: new versions of packages (`Directory.Packages.props`) and GitHub Actions are entered by hand.
- So they are not forgotten, the workflow **Update Check** lists newer NuGet packages every Monday in the summary of its run, and marks new major versions. It changes nothing.
- Locally, `dotnet list Hermes.sln package --outdated` shows the same.
- Each action is pinned to a commit, with its version in a comment.

**Docker images:** After a push, e.g. to `main`, the CI publishes the images of the API and the worker in the GitHub Container Registry. Each of them contains a list of all its packages (SBOM). It shows whether a new vulnerability affects an image:

```bash
docker buildx imagetools inspect ghcr.io/<owner>/<repository>-api:latest --format '{{ range .SBOM.SPDX.packages }}{{ .name }} {{ .versionInfo }}{{ println }}{{ end }}'
```

The images are **signed**: the CI attests where and how each one was built. This is SLSA build provenance, signed with a short-lived certificate from Sigstore, without a key that could leak. Before deploying an image, check that it was built by this repository:

```bash
gh attestation verify oci://ghcr.io/<owner>/<repository>-api:latest --owner <owner>
```

---

## Further Reading

| Topic | Document |
|---|---|
| Getting started in five minutes | [QUICKSTART.md](QUICKSTART.md) |
| REST API, errors, and supported searches | [src/Hermes.Api/README.md](src/Hermes.Api/README.md), [docs/api/openapi.json](docs/api/openapi.json) |
| Background worker and its jobs | [src/Hermes.Worker/README.md](src/Hermes.Worker/README.md) |
| Website, app, and design system | [src/Hermes.WebFrontend/README.md](src/Hermes.WebFrontend/README.md) |
| Monitoring and alerts | [deploy/docker/monitoring/README.md](deploy/docker/monitoring/README.md) |
| Why it is built this way | [docs/adr](docs/adr) |
| Sample mail (HTML and plain text) | [docs/assets/ExampleMail.eml](docs/assets/ExampleMail.eml) |

---

## License

This project is licensed under the MIT License — see the [LICENSE](LICENSE) file for details.

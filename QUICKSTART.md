# Hermes in 5 minutes

Hermes sends you the news you care about, at the times you choose, by mail. This page gets it running and shows where to read
on. The [README](README.md) has all details.

## 1. Start it

You need Docker. Without a NewsAPI.org key, Hermes uses made-up articles (demo mode).

```bash
git clone https://github.com/meelinaa/Hermes.git
cd Hermes/deploy/docker
cp .env.example .env        # fill in the secrets as the file explains, and set NEWS_DEMO_MODE=true
docker compose up -d --build
```

Developers who want hot reload run `scripts\dev.cmd` (Windows) or `./scripts/dev.ps1` instead. It starts MySQL, Redis, and
MailHog in Docker and the .NET services on this computer.

## 2. Try it

1. Open `http://localhost:7016` and register. Your browser's time zone is stored with the account.
2. Open MailHog at `http://localhost:8025`, take the code from the mail, and confirm your address in the profile.
3. Under **News**, create a newsletter: keywords, weekdays, and a time a few minutes from now.
4. Below the newsletter, **Vorschau laden** shows what it would contain now. Wait for the time, and the mail arrives in MailHog.
   The **Versandhistorie** below it shows each delivery.
5. Open Grafana at `http://localhost:3000`: the dashboard shows the sent newsletters, the mails, and the API. Alerts arrive
   in MailHog as well ([Monitoring](deploy/docker/monitoring/README.md)).

## 3. How it works

```
Browser (Blazor WebAssembly) ─► Website (BFF, cookies) ─► API ─► MySQL ◄─ Worker ─► NewsAPI.org, SMTP
                                                              └──── Hangfire jobs ─┘
```

- The **website** keeps the tokens in cookies that no script can read and forwards `/api/…` to the API.
- The **API** saves users and newsletters. It never sends mails itself, but queues jobs.
- The **worker** checks every minute which newsletters are due, fetches the articles, and sends the mails.
- The code follows a hexagonal architecture: `Domain` and `Application` know nothing about the database, mails, or HTTP.

## 4. Read on

| If you want to … | read |
|---|---|
| see all features, settings, and how to update | [README](README.md) |
| use the API | [src/Hermes.Api/README.md](src/Hermes.Api/README.md), [docs/api/openapi.json](docs/api/openapi.json) |
| understand the worker and its jobs | [src/Hermes.Worker/README.md](src/Hermes.Worker/README.md) |
| change the website or its design | [src/Hermes.WebFrontend/README.md](src/Hermes.WebFrontend/README.md) |
| know why it is built this way | [docs/adr](docs/adr) |
| see what a review found and what was fixed | [docs/review-report.html](docs/review-report.html), [docs/review-findings.md](docs/review-findings.md) |

## 5. Run the tests

```bash
dotnet test tests/Hermes.UnitTests
dotnet test tests/Hermes.WebFrontend.Client.Tests
node --test tests/Hermes.WebFrontend.JsTests/*.test.mjs
dotnet test tests/Hermes.IntegrationTests   # needs Docker
dotnet test tests/Hermes.BrowserTests       # needs Docker and Microsoft Edge
```

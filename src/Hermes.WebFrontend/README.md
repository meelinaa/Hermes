# Hermes Web Frontend

Blazor **Web App** (.NET 10) with **Interactive WebAssembly**: the server host serves HTML and static assets; interactive UI runs in the browser as **WebAssembly**. It sends its API requests (JWT + refresh token) to the website, which **forwards everything that starts with `/api/` to Hermes.Api** (`Hosting/ApiProxyExtensions.cs`). So the browser only needs the address of the website, and the API does not have to be public.

Full API documentation: [`../Hermes.Api/README.md`](../Hermes.Api/README.md).

### Role and scope

This frontend is for **defining and maintaining settings the Hermes worker needs** (scheduler / digest delivery) and for making **authentication observable**, for example **JWT**, refresh tokens, and session via the login and registration flows and the API client.

It also covers the **end-user experience**: **setting up and editing email digest preferences** (topics, cadence, content), **defining the outgoing mail** (what gets sent and how it reads), and choosing the **name users want to be addressed by**, wired to the API and worker.

---

## UI Screenshots

All PNGs live under **[`docs/assets/screenshots/`](../../docs/assets/screenshots/)**; paths below use **`../../docs/assets/screenshots/…`** relative to **`src/Hermes.WebFrontend/`**.

### Home (`/home`)

![Hermes home after sign-in: poster-style layout, welcome copy, top navigation.](../../docs/assets/screenshots/HomePage.png)

*After login, users land on **Home** (`AppHomeLayout`): welcome text, Swiss poster backdrop, and **top navigation** toward profile and news settings.*

### Login (`/login`)

![Login form in auth layout with split Swiss poster chrome.](../../docs/assets/screenshots/LoginPage.png)

*The **login** route calls `POST /api/v1/auth/login`; access and refresh tokens are stored in **local storage** (`AuthLayout` + `AuthSwissPoster`, `AuthTokenStore`).*

### Registration (`/register`)

![Registration page before submit.](../../docs/assets/screenshots/RestisterPage.png)

*Empty **registration** form. The file committed to the repo is still named **`RestisterPage.png`** (typo). Flow: `POST /api/v1/users`, then automatic login and redirect to `/home`.*

![Registration form with illustrative sample fields.](../../docs/assets/screenshots/FilledOutRegisterPage.png)

*Filled example useful for validating password rules, API errors, and the full registration UX.*

### E-mail verification (UI + local SMTP capture)

![Modal prompting for the six-digit verification code.](../../docs/assets/screenshots/VerificationPopup.png)

*Triggered from **`/user-settings`**; submits the code with `POST /api/v1/users/{id}/email-verifications/confirmations`. Resend and cooldown semantics follow the API behavior described under **Routing**.*

![MailHog web UI displaying the Hermes verification message.](../../docs/assets/screenshots/MailHogVerificationCode.png)

*This is **not** a Blazor screenshot—it shows **MailHog** (local SMTP sink): the outbound **verification email** composed by `Hermes.Notifications` during local debugging without a real mailbox.*

### News digest profiles (`/news-settings`, `/news-settings/new`)

The overview calls the paginated **`GET …/news`** API with **`page`** and **`pageSize`**. Defaults are **`pageSize = 20`** and **`page = 1`** ([`NewsSettingsPanel.razor`](Hermes.WebFrontend.Client/Components/NewsSettingsPanel.razor)). When there are **more profiles than fit one page** (for example **21+ rows** while **Pro Seite** is **20**), **Previous / Next** pagination appears under the cards. Users can switch **items per page** to **10**, **20**, or **50** using **Pro Seite** in the **same filter toolbar** as category filter, text filter (**Textfilter**), sort (**Sortierung**), and **Suchen**.

![Empty state with no digest profiles yet.](../../docs/assets/screenshots/EmptyNewsSettings.png)

_**`NewsSettingsPanel`** exposes a focused empty state with a clear call-to-action when the authenticated user still has zero `News` rows._

![Digest profile cards listed without filters.](../../docs/assets/screenshots/NewsCardOverview.png)

*Paginated **`NewsSubscriptionCard`** tiles (default **20** per page); **Previous / Next** appears whenever another page exists for the current filters.*

![Overview with active filters, search, or sort.](../../docs/assets/screenshots/NewsCardOverviewWithFilters.png)

*Same screen with filters—the client forwards **`NewsSubscriptionListCache`** query parameters (**page**, **pageSize**, sort, filters). Set **Pro Seite** before **Suchen** to change page size.*

![New or empty digest profile card form.](../../docs/assets/screenshots/NewsForm.png)

*Creating or editing a profile: keywords, languages/countries, categories, plus **weekdays & send times** for delivery.*

![Filled digest profile before save.](../../docs/assets/screenshots/NewsFormFilledOut.png)

*Realistic fixture for manual/demo validation of **`POST` / `PUT`** news mutations.*

### User profile (`/user-settings`)

![User settings page with verified e-mail.](../../docs/assets/screenshots/UserSettingsVerifiedMail.png)

*When **`UserScope.isEmailVerified`** is **true**, the UI shows verified email status (badge / calm baseline state).*

![User profile with pending e-mail verification.](../../docs/assets/screenshots/UserSettingsNotVerfiedMail.png)

*Warning + verification actions remain until e-mail succeeds. Repo filename: **`UserSettingsNotVerfiedMail.png`** (typo *Verfied*).*

### Generated newsletter preview (MailHog or browser tools)

![Cropped preview of rendered HTML newsletter.](../../docs/assets/screenshots/NewsMailSneekPeek.png)

*Output assembled by **`NewsletterHtmlService`**, usually inspected inside **MailHog** or dev tools—header, repeating article rows, and footer. Repo filename: **`NewsMailSneekPeek.png`** (*SneekPeek*).*

### Raw MIME sample (not a PNG)

Open [`../../docs/assets/ExampleMail.eml`](../../docs/assets/ExampleMail.eml) without the UI shell to inspect headers, multipart structure, and the HTML part emitted by the same pipeline.

---

## Projects in this folder

| Project | Role |
|--------|------|
| **Hermes.WebFrontend** | ASP.NET Core host: `Program.cs`, root `App.razor`, `Routes`, **MainLayout**, error/not-found pages, static assets under `wwwroot/` (global CSS, Swiss tokens). |
| **Hermes.WebFrontend.Client** | Blazor **WebAssembly** assembly: pages, layouts, components, `Program.cs` (DI, `HttpClient`, local storage), client `wwwroot/appsettings*.json`. |

The router loads routes from **both** assemblies; the default layout is **MainLayout** (full-viewport poster background + content slot for `@Body`).

---

## Prerequisites

- **.NET SDK** (solution targets .NET 10)
- **Hermes.Api** running (often `http://localhost:5165/` in docs) and a reachable **MySQL** database
- **No CORS needed:** the browser only talks to the website. Only other websites need to be allowed in `Cors:AllowedOrigins` of `Hermes.Api`.

---

## Configuration

**Website** (`Hermes.WebFrontend/appsettings.json` or environment variables):

| Key | Meaning |
|-----|---------|
| **`ApiBaseUrl`** | Where the website reaches the API, e.g. `http://localhost:5165` (default). The website does not start if this is not an `http` or `https` address. |
| **`ForwardedHeaders:KnownProxies`** / **`KnownNetworks`** | Trusted proxies in front of the website, e.g. one that handles HTTPS. The website uses the visitor's address and HTTPS information only from them, and passes both on to the API. |

**App in the browser** (`Hermes.WebFrontend.Client/wwwroot/appsettings.json`):

| Key | Meaning |
|-----|---------|
| **`Session:IdleTimeoutDays`** | Idle window for the client session (used with `AuthSessionService` / token handling). |

All requests go to the address of the website (`HostEnvironment.BaseAddress`). A separate **named** `HttpClient` without the auth handler is used for anonymous calls (e.g. refresh).

---

## Run locally

From `src/Hermes.WebFrontend`:

```bash
dotnet run
```

`Properties/launchSettings.json` profiles typically use **HTTPS** (`https://localhost:7016`) and **HTTP** (`http://localhost:5269`).

**Order:** start the API (and DB) first, then the website. If requests fail with **502**, the website cannot reach the API. In this case, check `ApiBaseUrl`.

---

## Routing and layouts

| Route | Page | Layout / notes |
|-------|------|----------------|
| `/` | `RootRedirect` | MainLayout; redirects to login or home depending on session. |
| `/login` | Login | **AuthLayout** (split form + `AuthSwissPoster`). |
| `/register` | Register | AuthLayout; password strength checklist (same rules as profile **new password**); `POST api/v1/users` then login, tokens in local storage, navigate to `/home`. |
| `/home` | Home | **AppHomeLayout** (top nav + main area); Swiss poster content. |
| `/news-settings`, `/news-settings/new` | News configuration | AppHomeLayout; list/edit via **`NewsSettingsPanel`** / **`NewsSubscriptionCard`**. List is **paginated** (default **`20`** rows per page); **Previous / Next** appears when there is more than one page. Change **page size** (**10** / **20** / **50**) via **Pro Seite** in the filter bar alongside category search, text filter, sort, and **Suchen**. |
| `/user-settings` | Profile | AppHomeLayout; name, e-mail, optional password change (`PUT api/v1/users` with `newPassword` / `currentPassword`). **E-mail verification**: badges (`UserScope.isEmailVerified`), warning when unverified, modal to enter **six-digit code** (`POST api/v1/users/{id}/email-verifications/confirmations`) and resend with cooldown (`POST api/v1/users/{id}/email-verifications`; if too many were sent, the wait time from `Retry-After` is shown). **Sessions**: sign out on all devices. **Password**: same rule checklist as registration for **new** password; submit button can look inactive while invalid but stay clickable for guidance; **wrong current password** shows an inline error under **Old password** (API returns **400** with `type` `https://hermes.dev/problems/wrong-current-password`). **E-mail change** clears verified state server-side until the user verifies again. |

Error pages: server components under `Hermes.WebFrontend/Components/Pages/` (e.g. `/Error`, status-code reexecute to not-found).

---

## Authentication (overview)

- **`AuthTokenStore`**: access and refresh tokens in **Blazored.LocalStorage**; load/persist helpers.
- **`AuthMessageHandler`**: adds `Authorization: Bearer` on outgoing API requests for the scoped `HttpClient`.
- **`AuthSessionService`**: session checks, refresh, idle timeout; uses the **named** `HttpClient` without Bearer for `POST api/v1/auth/refresh`. If the refresh fails, only **401** signs the user out. After any other failure (no connection, **429**, **5xx**), the tokens are kept, and the next request tries again.
- **`GlobalAuthGuard`**: wired in `App.razor`; on navigation, public paths (`/`, `/login`, `/register`, `/Error`) vs. protected routes; redirect to `/login` when there is no token.
- **`AuthLogoutService`**: signs out on this device by sending its refresh token (never an empty one, because that would sign out all devices), or on all devices. If signing out on all devices fails, the user stays signed in.
- **Server:** the web host serves every page to everyone (`AllowAnonymous` in `Program.cs`). The tokens only exist in the browser, so the server cannot know who is signed in, and the page contains no user data. The client and the API check the sign-in.

Public API endpoints include registration, login, and refresh. Protected calls use the JWT from the store.

---

## Service worker and offline page

- **`service-worker.js`** shows `offline.html` if Hermes cannot be reached. It only handles page visits, and these always come from the network. API calls and static files bypass it, so its cache contains only the offline page: no user data and no outdated files. Files with a hash in their name are already cached by the browser (`immutable`).
- **The app deliberately does not start offline**, because it has nothing to show without the API.
- **`hermes-pwa.js`** registers the service worker. It must be a separate file, because the Content-Security-Policy blocks inline scripts. `App.razor` passes the hashed name of `offline.html` as the version, so changing the page automatically updates the service worker and its cache.
- **Tests** (Node.js 20 or newer, from the repository root): `node --test tests/Hermes.WebFrontend.JsTests/service-worker.test.mjs`

---

## UI / design

- **Design tokens:** `wwwroot/css/swiss-tokens.css` (colors, typography, spacing).
- **Global styles:** `app.css`, `swiss-hermes.css`, `hermes-app-pages.css`.
- **MainLayout:** full-viewport “hermes” poster (fixed background) with color animation on accent layers; content above.
- **Home:** extra “rail” with vertical type and the same accent color animation.
- **Login/Register:** `AuthSwissPoster` with animated panel background (same palette as the poster).
- **`prefers-reduced-motion`:** disables poster color animations.

Components include `HermesBrand`, `HermesTopNavigation`, `NewsSettingsPanel`, `NewsSubscriptionCard`.

---

## Notable client services

| Service | Purpose |
|---------|---------|
| `UserProfileRefreshNotifier` | Singleton: after saving profile, notify other views (e.g. reload home welcome line). |
| `NewsSubscriptionListCache` | Builds paged `GET …/news` requests (query: page, pageSize, sort, filters); no response cache. |

---

## Known limitations

- **Blazor UI:** `Hermes.WebFrontend.Client.Tests` (bUnit) covers selected components; heavier flows stay in API integration tests.

---

## Folder layout

```
src/
├── Hermes.WebFrontend/               ← server host (this README lives here)
│   ├── Components/           App.razor, Routes, Layout/MainLayout, Pages (Error, NotFound)
│   ├── wwwroot/              global CSS, tokens
│   └── Program.cs
└── Hermes.WebFrontend.Client/        ← Blazor WebAssembly client
    ├── Components/           auth, news, navigation, …
    ├── Layout/               AuthLayout, AppHomeLayout
    ├── Pages/                Login, Register, Home, UserSettings, NewsSettings, RootRedirect
    ├── Services/             auth, news, user, …
    ├── wwwroot/appsettings*.json
    └── Program.cs

tests/
└── Hermes.WebFrontend.Client.Tests/  ← bUnit (component tests)
```

---

## Automated tests

**`Hermes.WebFrontend.Client.Tests`** (bUnit) exercises key Blazor components (e.g. `HermesBrand`). Backend paths the UI relies on (**auth**, **users**, **news**, **notification logs**) are covered by **`Hermes.IntegrationTests`** and **`Hermes.UnitTests`** (see [`Hermes.Api/README.md`](../Hermes.Api/README.md)).

Run all solution tests from the repository root:

```bash
dotnet test Hermes.slnx
```

Docker-backed API integration tests only:

```bash
dotnet test Hermes.slnx --filter "Integration=Docker"
```

---

## Build

```bash
dotnet build src/Hermes.WebFrontend/Hermes.WebFrontend.csproj
```

The client assembly builds as a dependency. **`dotnet build Hermes.slnx`** (from the repo root) builds the frontend together with the API, worker, and test projects.

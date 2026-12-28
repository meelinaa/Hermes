# Hermes Web Frontend

Blazor **Web App** (.NET 10) with **Interactive WebAssembly**: the server host serves HTML and static assets; interactive UI runs in the browser as **WebAssembly**. It sends its API requests to the website, which **adds the access token and forwards everything that starts with `/api/` to Hermes.Api** (`Session/` and `Hosting/ApiProxyExtensions.cs`). So the browser only needs the address of the website, the API does not have to be public, and no script can read the tokens.

Full API documentation: [`../Hermes.Api/README.md`](../Hermes.Api/README.md).

### Role and scope

This frontend is for **defining and maintaining settings the Hermes worker needs** (scheduler / digest delivery) and for **managing accounts**: registration, profile, signing in and out.

It also covers the **end-user experience**: **setting up and editing email digest preferences** (topics, cadence, content), **defining the outgoing mail** (what gets sent and how it reads), and choosing the **name users want to be addressed by**, wired to the API and worker.

---

## UI Screenshots

All PNGs live under **[`docs/assets/screenshots/`](../../docs/assets/screenshots/)**; paths below use **`../../docs/assets/screenshots/…`** relative to **`src/Hermes.WebFrontend/`**.

### Home (`/home`)

![Hermes home after sign-in: one poster for each newsletter.](../../docs/assets/screenshots/HomePage.png)

*After login, users land on **Home** (`AppHomeLayout`): the greeting and one **poster for each newsletter** (`NewsletterPosterCard`, Swiss Poster 2.0). Each one shows the next delivery in the time zone of the browser (`nextDeliveryUtc` of the API), the status, the weekdays, times, and topics, and a 24-hour clock with a red mark for each send time (grey while paused). Only the title is a link ("KI, Cloud bearbeiten"), so its name is its visible text, but it covers the whole poster. A click opens `/news-settings/{id}?from=home`. There, "Zurück zur Startseite" and saving lead back to the home page. Only `from=home` does this, so a link cannot lead elsewhere. The page shows placeholders while loading, an error with "Erneut versuchen", and, without newsletters, a link to create the first one. The vertical "hermes" rail is only shown from 1200 px.*

![Hermes home on a phone.](../../docs/assets/screenshots/HomePagePhone.png)

*On phones, the posters are below each other, and the clock moves above the text if a poster is narrow.*

![Hermes home in the dark design.](../../docs/assets/screenshots/HomePageDark.png)

*The same page in the **dark design**. The navigation contains a button for switching. The "hermes" rail has the same colors in both designs.*

![Hermes home in English.](../../docs/assets/screenshots/HomePageEnglish.png)

*The same page in **English**. The flag in the navigation shows the current language and switches to the other one (see **Languages**).*

### Login (`/login`)

![Login form in auth layout with split Swiss poster chrome.](../../docs/assets/screenshots/LoginPage.png)

*The **login** page (`AuthLayout` + `AuthSwissPoster`) calls `POST /session`. The website signs in at the API and stores the tokens in **cookies that scripts cannot read**.*

### Registration (`/register`)

![Registration page before submit.](../../docs/assets/screenshots/RegisterPage.png)

*Empty **registration** form. Flow: `POST /api/v1/users`, then automatic login and redirect to `/home`.*

![Registration form with illustrative sample fields.](../../docs/assets/screenshots/FilledOutRegisterPage.png)

*Filled example useful for validating password rules, API errors, and the full registration UX.*

### E-mail verification (UI + local SMTP capture)

![Modal prompting for the six-digit verification code.](../../docs/assets/screenshots/VerificationPopup.png)

*Triggered from **`/user-settings`**; submits the code with `POST /api/v1/users/{id}/email-verifications/confirmations`. The button for another code shows how long users have to wait (see **Routing**).*

![MailHog web UI displaying the Hermes verification message.](../../docs/assets/screenshots/MailHogVerificationCode.png)

*This is **not** a Blazor screenshot—it shows **MailHog** (local SMTP sink): the outbound **verification email** composed by `Hermes.Notifications` during local debugging without a real mailbox.*

### News digest profiles (`/news-settings`, `/news-settings/new`, `/news-settings/{id}`)

The overview calls the paginated **`GET …/newsletter-subscriptions`** API with **`page`** and **`pageSize`**. Defaults are **`pageSize = 20`** and **`page = 1`** ([`NewsSettingsPanel.razor`](../Hermes.WebFrontend.Client/Components/NewsSettingsPanel.razor)). When there are **more profiles than fit one page** (for example **21+ rows** while **Pro Seite** is **20**), **Previous / Next** pagination appears under the cards. Users can switch **items per page** to **10**, **20**, or **50** using **Pro Seite** in the **same filter toolbar** as category filter, text filter (**Textfilter**), sort (**Sortierung**), and **Suchen**.

![Empty state with no digest profiles yet.](../../docs/assets/screenshots/EmptyNewsSettings.png)

_**`NewsSettingsPanel`** exposes a focused empty state with a clear call-to-action when the user has no newsletters yet._

![Digest profile cards listed without filters.](../../docs/assets/screenshots/NewsCardOverview.png)

*The newsletters in **`NewsSettingsPanel`** (default **20** per page); **Previous / Next** appears whenever another page exists for the current filters.*

![Overview with active filters, search, or sort.](../../docs/assets/screenshots/NewsCardOverviewWithFilters.png)

*Same screen with filters. **`NewsSubscriptionApiClient`** sends them to the API (**page**, **pageSize**, sort, filters). Set **Pro Seite** before **Suchen** to change page size.*

![New or empty digest profile card form.](../../docs/assets/screenshots/NewsForm.png)

*Creating or editing a profile with **`NewsSubscriptionCard`**: keywords, languages/countries, categories, plus **weekdays & send times** for delivery.*

![Filled digest profile before save.](../../docs/assets/screenshots/NewsFormFilledOut.png)

*Realistic fixture for manual/demo validation of **`POST` / `PUT`** news mutations.*

### Live feed (`/feed`)

![Real search results in the live feed: the keyword "News", in German, with the category Lifestyle.](../../docs/assets/screenshots/LiveFeed.png)

*The articles are real results. Only their photos have been replaced in this screenshot, because press photos are protected by copyright: [piggy bank](https://commons.wikimedia.org/wiki/File:Golden_piggy_bank.jpg), [cemetery](https://commons.wikimedia.org/wiki/File:Autumn_landscape,_Homewood_Cemetery,_2021-11-06,_03.jpg), and [lasagne](https://commons.wikimedia.org/wiki/File:Lasagnes_de_courgettes_grill%C3%A9es.jpg), all free to use (CC0) from Wikimedia Commons.*

*NewsAPI can only filter English news by category, so the keyword and the language decide here (see [supported searches](../Hermes.Api/README.md#supported-searches)). In demo mode, the API returns made-up articles instead.*

*`ArticleImage` shows the images of articles, here and in the preview of a newsletter. Some news websites do not let others show their images, and some articles have none. A drawing in the colors of the design then replaces the image. In the preview, articles without an image stay without one, like in the mail.*

![Dialog for saving a search as a newsletter, in the dark design.](../../docs/assets/screenshots/SaveSearchDark.png)

*Every search can be saved as a newsletter.*

### User profile (`/user-settings`)

![User settings page with verified e-mail.](../../docs/assets/screenshots/UserSettingsVerifiedMail.png)

*When **`UserScope.isEmailVerified`** is **true**, the UI shows verified email status (badge / calm baseline state).*

![User profile with pending e-mail verification.](../../docs/assets/screenshots/UserSettingsNotVerifiedMail.png)

*The warning and the button remain until the address is verified.*

### Generated newsletter preview (MailHog or browser tools)

![Newsletter with real articles for the same search as in the live feed.](../../docs/assets/screenshots/NewsletterMail.png)

*Here, too, the free photos from the screenshot of the live feed replace those of the articles.*

*Output assembled by **`NewsletterRenderer`**, usually inspected inside **MailHog** or dev tools—header, repeating article rows, and footer.*

### Raw MIME sample (not a PNG)

Open [`../../docs/assets/ExampleMail.eml`](../../docs/assets/ExampleMail.eml) to see the headers, the plain text, and the HTML of a real newsletter. The worker sent it for the search in the screenshot of the live feed. It does not contain the photos of the articles, only links to them.

---

## Projects in this folder

| Project | Role |
|--------|------|
| **Hermes.WebFrontend** | ASP.NET Core host: `Program.cs`, sessions (`Session/`), forwarding API requests (`Hosting/`), root `App.razor`, static assets under `wwwroot/` (global CSS, Swiss tokens). |
| **Hermes.WebFrontend.Client** | Blazor **WebAssembly** assembly: router (`Routes.razor`), pages, layouts, components, `Program.cs` (DI, `HttpClient`), client `wwwroot/appsettings*.json`. |

All pages belong to the app, and the website sends the same page for all of them. The default layout is **AppHomeLayout**.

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
| **`ForwardedHeaders:KnownProxies`** / **`KnownNetworks`** | Trusted proxies in front of the website, e.g. one that handles HTTPS. The website uses the visitor's address and HTTPS information only from them, and passes both on to the API. **If a proxy handles HTTPS, set this.** Otherwise, the session cookies are not marked as `Secure`. |
| **`Session:IdleTimeoutDays`** | After this many days without any activity, users have to sign in again (1 to 365, default `7`). The website does not start with any other value. |

The app in the browser does not need any settings. It has two `HttpClient`s, one for API requests and one for `/session`. Both use the address of the website (`HostEnvironment.BaseAddress`) and send the header `X-Hermes-App`.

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
| `/` | `RootRedirect` | Opens `/login` or `/home`, depending on whether the user is signed in. |
| `/login` | Login | **AuthLayout** (split form + `AuthSwissPoster`). After signing in, it opens the page in `returnUrl` or `/home`. With two-factor sign-in, the API answers the right password with `two-factor-required`; the page then shows a field for the code (or a recovery code) with the keyboard focus, and sends the address, the password, and the code again through `POST /session`. A button goes back to the password. |
| `/forgot-password` | Forgot password | AuthLayout; linked from `/login` (**Passwort vergessen?**). Sends `POST api/v1/auth/password-reset-mails` and says the same for every address, so nobody learns which ones have an account. |
| `/reset-password` | New password | AuthLayout; opened with the link from the mail (`#user={id}&token={token}`). It reads both values behind `#`, so they never reach a server, and replaces the address with `/reset-password`, so the secret is not in the history. Same password checklist as registration; `POST api/v1/auth/password-resets`. If the link is incomplete, older than 60 minutes, already used, or not from the newest mail, it offers a new one. |
| `/register` | Register | AuthLayout; password strength checklist (same rules as profile **new password**); `POST api/v1/users` with the time zone of the browser (IANA name, left out if there is none), then automatic sign-in and `/home`. |
| `/home` | Home | **AppHomeLayout** (top nav + main area); one poster for each newsletter (`HomeViewModel`, `NewsletterPoster`). |
| `/news-settings` | Newsletters | AppHomeLayout; list in **`NewsSettingsPanel`**. It is **paginated** (default **`20`** rows per page); **Previous / Next** appears when there is more than one page. Change **page size** (**10** / **20** / **50**) via **Pro Seite** in the filter bar alongside category search, text filter, sort, and **Suchen**. Deleting a newsletter needs a confirmation. |
| `/news-settings/new`, `/news-settings/{id}` | Newsletter form | AppHomeLayout; **`NewsSubscriptionCard`** creates or changes a newsletter and loads an existing one first. It asks before unsaved changes are lost. After saving, it opens the list. Below a saved newsletter, **`NewsletterActivity`** shows its deliveries of the last 90 days (`GET …/deliveries`, 10 at a time, in the time zone of the browser) and, on request, a preview with the subject and articles it would send now (`GET …/preview`, counts as a live search). |
| `/user-settings` | Profile | AppHomeLayout; name, e-mail, and password (`PUT api/v1/users/{id}`). A new e-mail address or password needs the **current password**. **Deleting the account** (`POST api/v1/users/{id}/deletions`) needs it, too. The page asks before unsaved changes are lost. When it is closed, all entered passwords are forgotten. **E-mail verification**: badges (`UserScope.isEmailVerified`), warning when unverified, dialog to enter the **six-digit code** (`POST api/v1/users/{id}/email-verifications/confirmations`). It sends a code when it opens (`POST api/v1/users/{id}/email-verifications`) and shows how long users have to wait for another one (60 seconds, or the time from `Retry-After`). If a code has just been sent, e.g. automatically after registering, it only shows this wait time instead of an error. **Time zone** (`TimeZoneSection`): the IANA time zone in which the send times apply (`PUT api/v1/users/{id}/time-zone`), with a button to take the one of the browser if it differs. **Two-factor sign-in** (`AuthenticatorSection`): set up with the password, a QR code (drawn in the browser with `Net.Codecrete.QrCodeGenerator`) and the key for typing it in, and the first code from the app; then the 10 recovery codes are shown once, also as a file to save. Turning it off and new recovery codes need the password and a code. Each step moves the keyboard focus to its first field (`api/v1/users/{id}/authenticator/…`). **Sessions**: sign out on this device (`SignOutButton`, next to the title) or on all devices. **Password**: same rule checklist as registration for **new** password; submit button can look inactive while invalid but stay clickable for guidance; **wrong current password** shows an inline error under **Aktuelles Passwort** (API returns **400** with `type` `https://hermes.dev/problems/wrong-current-password`). **E-mail change** clears verified state server-side until the user verifies again. |

For unknown addresses, the website responds with **404** but still sends the app, which shows its page `/not-found` with a link to the start page.

---

## Authentication (overview)

The website keeps the tokens in cookies, and the app never gets them (*Backend for Frontend*). The reasons are in [ADR-004](../../docs/adr/ADR-004-session-cookies-backend-for-frontend.md).

**Website** (`Session/`)

- **`SessionCookies`**: one cookie each for the access and refresh token, with `HttpOnly` and `SameSite=Strict`. With HTTPS, they also have `Secure` and the prefix `__Host-Http-`. They expire with the refresh token, or after `Session:IdleTimeoutDays` without any activity.
- **`SessionEndpoints`**: the endpoints for the app. Their responses never contain tokens:

  | Endpoint | Purpose |
  |----------|---------|
  | `GET /session` | Returns who is signed in (`userId`, `name`), or **204** if nobody is. Works without the API. |
  | `POST /session` | Signs in with `email` and `password`. Errors of the API stay unchanged. **502** if the API is not available or its response is invalid. |
  | `POST /session/renew` | Renews the tokens, even if they have not expired. Returns the user, **204** if the session has ended, or **503** if this is not clear for now. |
  | `DELETE /session` | Signs out on this device. Works without the API. |
  | `DELETE /session/all` | Signs out on all devices. If this fails (**503**), the user stays signed in and can try again. |

- **`AccessTokenMiddleware`**: adds the access token to the app's API requests and renews it first if it has expired. Requests at the same time share one renewal. Cookies are not forwarded, and caches must not store the responses (`no-store`).
- **Outages**: the session only ends if the API rejects the refresh token (**401**). After any other problem (no connection, **429**, **5xx**), the website returns **503** and keeps the cookies, and the next request tries again.
- **Other websites** cannot use the session: the endpoints need the header `X-Hermes-App` (otherwise **400**), and other API requests do not get the access token. Browsers do not let other websites send this header.

**App**

- **`UserSession`**: signs in and out and knows who is signed in. If the website cannot be reached, it asks again every 2 seconds. Until then, users do **not** count as signed out, because Blazor would remember this. After 3 seconds, a hint appears (`Routes.razor`).
- **`SessionMessageHandler`**: if the API responds with **401**, the session is renewed and the request is sent once more. If the API rejects it again, the session ends.
- **`RedirectToLogin`**: replaces pages with `[Authorize]` if nobody is signed in. It opens `/login?returnUrl=…`, so users get to the requested page after signing in, e.g. from a link in a mail. **Other websites are not allowed** in `returnUrl` (`LoginViewModel`). Otherwise, a link to the real login page could lead to a copy of Hermes. It is important to open the checked, complete address, because browsers read some texts differently than .NET. For example, they treat `/\` like `//`.
- **`SessionMonitor`**: if the session ends or another user signs in, the app restarts, so no data of the previous user remains. This also discards unsaved changes without asking.
- **`hermes-session.js`**: checks who is signed in when the user returns to the tab, because all tabs share the session. It also restarts the app. **It must be loaded before Blazor**, because browsers call the listeners of `beforeunload` in the order in which they were added. Otherwise, Blazor would ask about unsaved changes first. It also deletes tokens that older versions stored in the browser.
- **Pages**: the website sends every page to everyone (`AllowAnonymous` in `Program.cs`), because the pages contain no user data. The app and the API check who is signed in.

Registration is public in the API. Everything else that the app uses requires the access token.

---

## Service worker, offline page, and installation

- **`service-worker.js`** shows `offline.html` if Hermes cannot be reached. It only handles page visits, and these always come from the network. API calls and static files bypass it, so its cache contains only the offline page: no user data and no outdated files. Files with a hash in their name are already cached by the browser (`immutable`).
- **The app deliberately does not start offline**, because it has nothing to show without the API.
- **`hermes-pwa.js`** registers the service worker. It must be a separate file, because the Content-Security-Policy blocks inline scripts. `App.razor` passes the hashed name of `offline.html` as the version, so changing the page automatically updates the service worker and its cache.
- **`manifest.json`** lets users install Hermes as an app. Its icons are in `icons/`: two normal ones, and a *maskable* one that systems cut into different shapes. Only a circle with 80 % of its width is always visible, so the Hermes mark must stay inside. `WebHostPageTests` checks that all icons have the sizes from the manifest.
- **Tests** (Node.js 20 or newer, from the repository root): `node --test tests/Hermes.WebFrontend.JsTests/service-worker.test.mjs`

---

## Error messages

Users always see a message in their language that tells them what they can do. Details for developers are in the browser's console.

- **`HermesApiClient`** sends all requests to the API. The other clients only describe their requests. There is one message for all requests without a usable answer: no connection, a timeout, or an answer that is not from Hermes, e.g. from the login page of a Wi-Fi network (`ConnectionProblem`).
- **`ApiResponseReader`** explains errors of the API, whose own texts are English. It uses the problem type, the names of the rejected inputs, or the status code, in this order. **New problem types and inputs need a text there.** A test checks this for inputs.
- **`HermesErrorBoundary`** replaces the page after an unexpected error. Trying again or opening another page shows the content again.
- **`#blazor-error-ui`** in `App.razor` appears if the app crashes, and Blazor makes its buttons work. **`#hermes-start`** is visible until the app has started. After 10 seconds, it also shows a button for reloading the page (`hermes-start.js`). It does not need Blazor, so it also helps if the app does not start at all.
- **`error.html`** appears after an unexpected error on the website. It is deliberately not a Blazor page: after an error, Blazor runs all components on the server, where the services of the app are missing. So it would only cause another error. In development, ASP.NET Core shows the details instead.

---

## Languages

The website is in German or English. The button with the flag in the navigation (`LanguageToggle`) shows the current language and changes to the other one.

- **Texts:** `Resources/Texts.resx` (German) and `Texts.en.resx` contain all texts of the app. The build creates the class `Texts` from them, so a missing text is a build error: `@Texts.SignIn`. **New texts need both files.** `NewsLabels` contains the names of categories, languages, countries, and weekdays.
- **Values in sentences:** `Texts.ListDelete.With(title)` fills in texts and numbers. The component `FormattedText` fills in links and emphasized words. Do not join parts of sentences, because the word order can be different in the other language.
- **Which language:** the website reads the cookie `.AspNetCore.Culture` that the button writes (`hermes-language.js`), or else the languages of the browser. Visitors who speak neither of them see German. `<html lang>` contains the result, and `hermes-start.js` starts the app with it.
- **Changing it** loads the page again, because .NET only loads the texts of one language when the app starts. If there are unsaved changes, the browser asks first.
- **Latest news:** the live feed starts with news in the language of the app.
- **Not translated:** the mails and the page for unsubscribing, because they come from the API and the worker, which do not know the language. `offline.html` and `error.html` cannot know it either, so they contain both languages.
- **Tests:** `languages.test.mjs` checks that both languages have the same texts and placeholders, that every text is used, and that no component contains a German text. The other tests expect German texts. `[English]` runs a test with the English app.

---

## UI / design

- **Design tokens:** `wwwroot/css/swiss-tokens.css` is the only file with colors (and shadows). Its tokens are named by their role, so the names are right in both designs: `--paper` (page), `--surface` (cards, panels, dialogs), `--surface-field` (fields and pills), `--ink` (texts, lines, and solid elements in the poster style) with `--on-ink` on top of it, `--text` and `--text-muted`, `--border-subtle` and `--divider`, `--accent` with `--accent-strong` for normal texts and behind texts, which then need `--on-accent`, as well as tokens for states (`--danger`, `--badge-*`, `--notice-*`) and messages (`--toast-*`). `[data-theme="dark"]` only changes their values, so a component never needs its own rule for the dark design. The dark design uses real black (`#000000`) and neutral greys. Only the vertical words on the home page have the same colors in both designs (`--rail-*`). All of them are readable in both designs (at least 4.5:1, or 3:1 for large texts). `design-tokens.test.mjs` fails if a style sheet contains a color, uses a token that does not exist, hides a missing one with a fallback (`var(--x, #fff)`), if the dark design defines a token of its own, or if a token is not used.
- **No CSS framework:** `wwwroot/css/hermes-base.css` contains the base styles for all elements (based on the "Reboot" of Bootstrap 5.3, but only what Hermes uses) and `.hermes-input` for text fields. Bootstrap is not loaded any more. When it was removed, screenshots of 18 states of all pages, in both designs, on a computer and a phone, were compared before and after: all 70 matched.
- **Component styles:** `Name.razor.css` only applies to the elements in `Name.razor`, not to those of other components that it uses. Styles for several components belong in the global files. `StylesheetTests` finds styles that a component needs but that only exist for another one, and unused styles.
- **Global styles:** `swiss-tokens.css`, `hermes-base.css`, `swiss-hermes.css`, `app.css`, `hermes-app-pages.css`, in this order.
- **Navigation:** the name of the app is on the left, the pages are in the middle, and the settings of the app (language and design) are on the right. All links and buttons have the same height (`--nav-control-height`). The bar stays at the top (`sticky`) but takes its own space, so it never hides the page. On small screens (up to 900 px), a **burger button** replaces the links. The menu opens below the bar (`aria-expanded`). Choosing a page, Escape (the focus returns to the button), and Tab or a click into the page close it, so it never covers fields that the user works in (`NavigationMenu`, `AppHomeLayout`).

![The open burger menu on a phone.](../../docs/assets/screenshots/NavigationMenuPhone.png)
- **Titles:** each page needs its own `<PageTitle>`. This only works if `HeadOutlet` in `App.razor` has the same render mode as `Routes`. `<title>Hermes</title>` is only visible until the app has started. `HeadOutlet` then removes it, and only uses its text for pages without their own title.
- **Headings:** each page needs exactly one `<h1>`. When the page opens, `FocusOnNavigate` moves the focus there, so screen readers read it. Sections and cards start with `<h2>`. The layouts contain `<main>`, except for the pages for signing in and registering, which contain their own.
- **Names:** each control needs a name, e.g. from its `<label>` or from `aria-label`. If it has a visible text, the name must contain this text. In lists, the name also says which entry it belongs to, e.g. „Klima“ löschen.
- **Forms:** use `<form novalidate @onsubmit="…">` with a button of the type `submit`, so Enter sends them. All other buttons need the type `button`. With `novalidate`, only the messages of Hermes appear instead of those of the browser. Enter in a dropdown does not send the form around it (`hermes-dropdown.js`).
- **States:** ARIA states need a text, e.g. `aria-pressed="@(isActive ? "true" : "false")"`. With a `bool`, [Blazor leaves out the attribute or its value](https://learn.microsoft.com/en-us/aspnet/core/blazor/components/#conditional-html-element-attributes-and-dom-properties), so screen readers do not know the state. `AriaStateTests` finds this, but axe does not.
- **Accessibility tests:** `AccessibilityTests` checks all pages and most dialogs with axe. **Add new pages and dialogs there.** Automatic checks only find some of the problems.
- **Home:** extra “rail” with vertical type and the same accent color animation.
- **Login/Register:** `AuthSwissPoster` with animated panel background (same palette as the poster).
- **Focus:** `--focus-outline` shows which element has the focus. `:focus-visible` in `app.css` applies to everything, so do not remove outlines. Elements on dark or colorful backgrounds may need another `outline-color` (at least 3:1). The focus also must not be hidden. Because of `scroll-padding-top` and `scroll-padding-bottom`, browsers scroll elements into the area between the navigation and the messages, and dropdowns close when the focus leaves them. `KeyboardTests` checks this on all pages.
- **`prefers-reduced-motion`:** if users have turned off movements in their system, `app.css` ends all animations right away. Delays still work.

Components include `HermesBrand`, `HermesTopNavigation`, `NewsSettingsPanel`, `NewsSubscriptionCard`, and:

- **`HermesDialog`**: use it for all dialogs. It is a native `<dialog>`, so the browser keeps the focus inside, closes it with Escape, and returns the focus afterwards. Only scripts can open it like this (`hermes-dialog.js`). Mark the element that should get the focus first with `autofocus`. Close dialogs together with their page, because most view models live as long as the app.
- **`PasswordField`**: a password with a button to show it, a hint, and an error. Use `PreventAutofill` for passwords that confirm something, so the browser does not fill in a saved password on its own.
- **`PasswordToggle`**: the button that shows or hides a password. `app.css` hides the browser's own one.
- **`UnsavedChanges`**: asks before unsaved changes are lost. Before the page is closed or reloaded, only the browser can ask. `HasChanges` must be a function, because a value from the last rendering could be outdated after saving. Render the page after each change, so the browser knows whether to ask.
- **`ToastContainer`**: shows short messages at the bottom, so they do not cover the navigation. Screen readers read each one once, without interrupting the user. Messages disappear after 8 seconds, but not while the mouse or the focus is on one of them. Errors stay until the user closes them. The same message only appears once (`ToastNotificationService`).
- **`LoadError`**: tells users why something could not be loaded, and lets them try again.

---

## Notable client services

| Service | Purpose |
|---------|---------|
| `UserProfileRefreshStore` | Singleton: after saving the profile, it notifies other views (e.g. to reload the welcome line on the home page). |
| `NewsSubscriptionApiClient` | Loads pages of the user's newsletters (`GET …/newsletter-subscriptions` with page, pageSize, sort, and filters), loads one, and creates, changes, turns on or off, and deletes newsletters. It does not cache anything. |

---

## Known limitations

- **Blazor UI:** `Hermes.WebFrontend.Client.Tests` (bUnit) covers selected components; heavier flows stay in API integration tests.

---

## Folder layout

```
src/
├── Hermes.WebFrontend/               ← server host (this README lives here)
│   ├── Components/           App.razor
│   ├── Hosting/              forwarding API requests, trusted proxies
│   ├── Session/              cookies, endpoints for signing in and out, access token for API requests
│   ├── wwwroot/              global CSS, tokens, offline and error page, icons
│   └── Program.cs
└── Hermes.WebFrontend.Client/        ← Blazor WebAssembly client
    ├── Components/           auth, news, navigation, …
    ├── Layout/               AuthLayout, AppHomeLayout
    ├── Resources/            texts in German and English
    ├── Pages/                Login, Register, Home, LiveFeed, UserSettings, NewsSettings, Newsletter, NotFound, RootRedirect
    ├── Services/             auth, news, user, …
    ├── wwwroot/appsettings*.json
    └── Program.cs

tests/
├── Hermes.WebFrontend.Client.Tests/  ← app (bUnit) and website
└── Hermes.WebFrontend.JsTests/       ← scripts, design tokens, and languages (Node.js)
```

---

## Automated tests

**`Hermes.WebFrontend.Client.Tests`** covers the app (components with bUnit, services, and view models) and the real website: its pages, forwarded API requests, and sessions. Backend paths the UI relies on (**auth**, **users**, **news**, **notification logs**) are covered by **`Hermes.IntegrationTests`** and **`Hermes.UnitTests`** (see [`Hermes.Api/README.md`](../Hermes.Api/README.md)).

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

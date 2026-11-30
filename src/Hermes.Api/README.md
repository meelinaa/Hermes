# Hermes API

REST API for user management, JWT-based authentication, personalized news configuration, and notification logs. JSON property names use **camelCase**. All HTTP routes are prefixed with **`/api/v1/`** (see [API versioning](#api-versioning)). In **Development**, OpenAPI metadata is exposed (see [OpenAPI](#openapi-and-documentation)).

## API versioning

- **Path versioning:** Every resource URL starts with **`/api/v1/`**. The `v1` segment is the API revision exposed to clients.
- **Breaking changes:** When URLs or response contracts change incompatibly, introduce **`/api/v2/`** (or the next major segment) and keep **`v1`** until consumers migrate; document deprecation in release notes.
- **Non-breaking changes:** New optional JSON fields, new endpoints under the same `v1` prefix, or tightened validation may ship without a new version when clients remain compatible.

---

## Authentication

- **Anonymous** endpoints: user registration, login, token refresh, and the unsubscribe link in newsletters.
- **Protected** endpoints: send a JWT in the header: `Authorization: Bearer <accessToken>`.
- Access tokens are short-lived; use **refresh** to obtain a new pair without re-entering credentials.
- Refresh tokens are opaque strings; only a hash is stored server-side. Each refresh replaces the token with a new one.
- For **30 seconds** after that, the old token returns the same new token again. So several tabs can refresh at the same time, and a client can try again if a response gets lost. If the old token is used later, or after the new one has been used, somebody may have stolen it. The whole session then ends (**401**).

Configuration for signing and validation lives under the `Jwt` section (see `appsettings*.json`). Production secrets should be supplied via environment variables (e.g. `Jwt__SigningKey`), not committed to source control. Except in development, the API does not start with a signing key that was ever published in this repository.

---

## Endpoints overview


| Method   | Path                                                 | Auth | Description                                                                                           |
| -------- | ---------------------------------------------------- | ---- | ----------------------------------------------------------------------------------------------------- |
| `POST`   | `/api/v1/auth/login`                                 | No   | Login with the email address; returns access + refresh tokens                                                                |
| `POST`   | `/api/v1/auth/refresh`                               | No   | Rotate refresh token for new access + refresh                                                         |
| `POST`   | `/api/v1/auth/logout`                                | Yes  | End one session (with its refresh token) or the sessions on all devices (without a token)             |
| `POST`   | `/api/v1/users`                                      | No   | Register a new user                                                                                   |
| `PUT`    | `/api/v1/users/{id}`                                 | Yes  | Update user; a new email address or password needs `currentPassword`                                  |
| `POST`   | `/api/v1/users/{id}/email-verifications`             | Yes  | Queue verification e-mail for the authenticated user id (ownership checked, limited)                   |
| `POST`   | `/api/v1/users/{id}/email-verifications/confirmations` | Yes | Submit six-digit e-mail verification code (`userId` + `code` in body)                                |
| `GET`    | `/api/v1/users/{id}`                                 | Yes  | Get user by id                                                                                        |
| `GET`    | `/api/v1/users/by-email/{email}`                     | Yes  | Get user by email (URL-encode `@` as `%40`)                                                           |
| `POST`   | `/api/v1/users/{id}/deletions`                       | Yes  | Delete user and all their data; needs `currentPassword`                                               |
| `GET`    | `/api/v1/users/{userId}/newsletter-subscriptions`    | Yes  | Paged list (`page`, `pageSize`, `afterId`, `sort`, `q`, `category`), see notes below                  |
| `GET`    | `/api/v1/users/{userId}/newsletter-subscriptions/{newsId}` | Yes | Get one subscription                                                                             |
| `POST`   | `/api/v1/users/{userId}/newsletter-subscriptions`    | Yes  | Create a subscription                                                                                 |
| `PUT`    | `/api/v1/users/{userId}/newsletter-subscriptions/{newsId}` | Yes | Replace all settings of a subscription, see below                                                                            |
| `PATCH`  | `/api/v1/users/{userId}/newsletter-subscriptions/{newsId}` | Yes | Turn a subscription on or off |
| `DELETE` | `/api/v1/users/{userId}/newsletter-subscriptions/{newsId}` | Yes | Delete one subscription                                                                          |
| `DELETE` | `/api/v1/users/{userId}/newsletter-subscriptions`    | Yes  | Delete all subscriptions of the user                                                                  |
| `POST`   | `/api/v1/users/{userId}/notification-logs`           | Yes  | Append a notification log entry                                                                       |
| `POST`   | `/api/v1/news/preview`                               | Yes  | Live search with a daily limit (`keywords`, `categories`, `languages`, `countries`), see notes below |
| `GET`    | `/api/v1/newsletter-subscriptions/unsubscribe`       | No   | HTML confirmation page for the unsubscribe link (`token`); changes nothing                            |
| `POST`   | `/api/v1/newsletter-subscriptions/unsubscribe`       | No   | Unsubscribes (`token`), also as one-click request from mail clients (RFC 8058)                        |


**Health (no auth):** `GET /health/live` (liveness), `GET /health/ready` (readiness, includes database).

---

## Errors

- Validation failures (FluentValidation) return **400** with `application/problem+json` (`ValidationProblemDetails`).
- Resources of other users look like missing ones (**404**), e.g. subscriptions on your own route or `GET /api/v1/users?email=…`. Only routes of another user return **403**.
- Domain-specific failures are mapped to **404**, **403**, **409**, **400**, etc. via the global exception handler (see `Hosting/ApiApplicationPipelineExtensions.cs`).
- Unexpected errors return **500** with a generic problem body (no exception message in production-oriented responses).
- Requests that take longer than 30 seconds are canceled and return **504** with a problem body.

**Typed problems (RFC 7807 `type`)**: clients can branch on `type` in the JSON body:


| Situation                                                                | HTTP    | `type` (constants: `HermesProblemTypeConstants`)    |
| ------------------------------------------------------------------------ | ------- | ----------------------------------------------------- |
| Wrong `currentPassword` when changing the email address or password, or deleting the user | **400** | `https://hermes.dev/problems/wrong-current-password`  |
| Registering or changing to an email address that another user already has | **409** | `https://hermes.dev/problems/email-already-exists` |
| Saving an **active** subscription without a verified email address       | **403** | `https://hermes.dev/problems/email-not-verified`      |
| Creating more than 10 subscriptions                                      | **409** | `https://hermes.dev/problems/subscription-limit-reached` |
| Requesting another verification e-mail too soon or too often (see `Retry-After`) | **429** | `https://hermes.dev/problems/verification-mail-limit-reached` |
| Starting a live search after the daily limit has been reached (see `Retry-After`) | **429** | `https://hermes.dev/problems/news-preview-limit-reached` |
| Live search or active subscription that needs a keyword (see [supported searches](#supported-searches)) | **400** | `https://hermes.dev/problems/news-keyword-required` |
| Live search or active subscription with unsupported languages or countries | **400** | `https://hermes.dev/problems/unsupported-news-filter` |
| Starting a live search while the news API does not work or its key is missing | **503** | `https://hermes.dev/problems/news-search-unavailable` |
| Verification code wrong or expired                                       | **400** | *(no stable `type`; use status + `title`/`detail`)*   |


All texts are English and written for developers. The app shows its own German messages instead (`ApiResponseReader`), so **new types also need a message there**.

---

## JSON request and response shapes

The sections below show typical payloads. **Authoritative property lists** are the C# types in the referenced files (controllers include additional XML examples where noted).

### Auth

**Login**: request type `[LoginRequest](../Hermes.Application/DTOs/Login/LoginRequest.cs)` (namespace `Hermes.Application.DTOs.Login`).

```json
{
  "email": "user@example.com",
  "password": "your-plain-password"
}
```

**Login**: success response (anonymous object from `AuthController`; not a named DTO):

```json
{
  "success": true,
  "userId": 1,
  "accessToken": "<jwt>",
  "tokenType": "Bearer",
  "expiresAt": "2026-03-29T12:00:00.0000000Z",
  "refreshToken": "<opaque-refresh-token>",
  "refreshTokenExpiresAt": "2026-04-28T12:00:00.0000000+00:00"
}
```

**Refresh**: request `[RefreshRequest](../Hermes.Application/DTOs/RefreshRequest.cs)`.

```json
{
  "refreshToken": "<opaque-refresh-token>"
}
```

**Refresh**: success response:

```json
{
  "success": true,
  "accessToken": "<jwt>",
  "tokenType": "Bearer",
  "expiresAt": "2026-03-29T12:15:00.0000000Z",
  "refreshToken": "<new-opaque-refresh-token>",
  "refreshTokenExpiresAt": "2026-04-28T12:15:00.0000000+00:00"
}
```

**Logout**: optional body `[LogoutRequest](../Hermes.Application/DTOs/LogoutRequest.cs)`. Requires `Authorization: Bearer`.

Sign out on this device only. Any refresh token of the session works, even if it has been replaced since. **401** if the token does not belong to the user:

```json
{
  "refreshToken": "<opaque-refresh-token>"
}
```

Sign out on **all devices**. This is also what an empty or missing token does, so clients must never send one by accident:

```json
{}
```

Success: **204 No Content**. Access tokens that were already issued stay valid until they expire (`Jwt:AccessTokenMinutes`).

*More inline examples:* `[Controllers/AuthController.cs](Controllers/AuthController.cs)` (`<remarks>` on `Login`).

---

### Users

**Register** body is `[RegisterUserRequest](../Hermes.Application/DTOs/User/RegisterUserRequest.cs)` (`name`, `email`, `password`; extra JSON properties are ignored). **Profile update** uses `[UserProfileUpdateRequest](../Hermes.Application/DTOs/User/UserProfileUpdateRequest.cs)` (`newPassword` / `currentPassword`, not the full `User` JSON). Success responses use `[UserResponse](../Hermes.Application/DTOs/User/UserResponse.cs)` for register, profile GET, profile PUT, and successful verification-code submission. Queued verification mail: `[SendVerificationMailResponse](../Hermes.Application/DTOs/User/SendVerificationMailResponse.cs)`.

**Register** (`POST /api/v1/users`): example (`password` is hashed server-side with BCrypt):

```json
{
  "name": "Max Mustermann",
  "email": "max@example.com",
  "password": "plain-password-here"
}
```

**Rules for new passwords** (when registering and changing them): at least 8 characters, not only spaces, and at most **72 bytes** in UTF-8. An umlaut has two bytes, most emojis have four. BCrypt would ignore everything after that, so any ending would be accepted when signing in. Passwords are always used exactly as entered, including spaces at the start and end. Existing passwords keep working.

**Update** (`PUT /api/v1/users/{id}`): body type `[UserProfileUpdateRequest](../Hermes.Application/DTOs/User/UserProfileUpdateRequest.cs)`. Success body is **`UserResponse`** (current profile after save). Omit `newPassword` (or send empty) to keep the existing password. **A new email address or password needs `currentPassword`**, because both are needed to sign in. Otherwise, somebody else, e.g. at an unlocked computer, could lock the user out. The same address with other capital letters is not a new one. At most **8 requests per minute** and IP address are possible, as when signing in.

```json
{
  "id": 1,
  "name": "Max Mustermann",
  "email": "max@example.com",
  "newPassword": null,
  "currentPassword": null
}
```

Password change example:

```json
{
  "id": 1,
  "name": "Max Mustermann",
  "email": "max@example.com",
  "newPassword": "New_Secret_1!",
  "currentPassword": "Old_Secret_1!"
}
```

If the **e-mail address changes**, persistence resets `**isEmailVerified`** to `false` until the user completes verification again. A code sent to the old address can no longer be used, and no newsletters are sent until the new address is verified.

**Delete** (`POST /api/v1/users/{id}/deletions`): deletes the user and all their data, also with a limit of 8 requests per minute. This is not a `DELETE` request, because these should not have a body. Success: **204 No Content**.

```json
{
  "currentPassword": "Secret_1!"
}
```

**Get user**: success body is **`UserResponse`**:

```json
{
  "name": "Max Mustermann",
  "email": "max@example.com",
  "userId": 1,
  "isEmailVerified": true
}
```

**E-mail verification**: queue mail for account id (same auth rules as other user routes):

`POST /api/v1/users/1/email-verifications` → **202** with **`SendVerificationMailResponse`** `{ "userId": 1, "email": "max@example.com" }` (implementation queues the message with a time-limited code). The caller must be authorized to access the user id.

To prevent spam, verification e-mails are limited to **one every 60 seconds and 10 in 24 hours, per user and per address**. This includes the e-mails sent after registration and after an e-mail change, and deleting the account does not reset the limit. If it is reached, this endpoint returns **429** with a `Retry-After` header (in seconds, also readable by the browser). A registration or e-mail change still succeeds, but no e-mail is sent. E-mails that could not be sent do not count.

Confirm code (`POST /api/v1/users/1/email-verifications/confirmations`): body `[UserVerificationCodeRequest](../Hermes.Application/DTOs/User/UserVerificationCodeRequest.cs)`:

```json
{
  "userId": 1,
  "code": 123456
}
```

→ **200** with **`UserResponse`** when the code matches and is not expired (includes updated `isEmailVerified`). **400** when the code is wrong or expired (problem body without a stable `type`).

*More inline examples:* `[Controllers/UsersController.cs](Controllers/UsersController.cs)` (`SetNewUser`, `UpdateUser`).

---

### News

Entity: `[News](../Hermes.Domain/Entities/News.cs)`. Enums: `[NewsCategory](../Hermes.Domain/Enums/NewsCategory.cs)`, `[Language](../Hermes.Domain/Enums/Language.cs)`, `[Country](../Hermes.Domain/Enums/Country.cs)`, `[Weekdays](../Hermes.Domain/Enums/Weekdays.cs)`.

The API uses `System.Text.Json` with **string enums** (`JsonStringEnumConverter`), so enum fields appear as enum member names in JSON (e.g. `"Technology"`, `"Monday"`).

**Create** (`POST /api/v1/users/{userId}/newsletter-subscriptions`): example (the user id in the URL must match the JWT):

```json
{
  "keywords": ["markets", "climate"],
  "category": ["Business", "Environment"],
  "languages": ["English", "German"],
  "countries": ["Germany", "Austria"],
  "sendOnWeekdays": ["Monday", "Wednesday", "Friday"],
  "sendAtTimes": ["08:00:00", "18:30:00"]
}
```

**Create**: success body [`CreateNewsResponse`](../Hermes.Application/DTOs/News/CreateNewsResponse.cs):

```json
{
  "userId": 1,
  "subscriptionId": 42
}
```

**Update** (`PUT /api/v1/users/{userId}/newsletter-subscriptions/{newsId}`): same editable fields as create, plus `id` (required, greater than 0). The subscription is selected by the id in the URL. This **replaces all settings**: filters that are left out are removed, and `sendOnWeekdays` and `sendAtTimes` are required. Only `isEnabled` is optional. If it is left out, the subscription stays active or paused.

**Turn on or off** (`PATCH /api/v1/users/{userId}/newsletter-subscriptions/{newsId}`): `{ "isEnabled": false }` pauses a subscription, and `true` turns it on again. Nothing else changes. `isEnabled` is required (**400** otherwise).

**List / get**: response items are [`NewsResponse`](../Hermes.Application/DTOs/News/NewsResponse.cs) (API projection of persisted `[News](../Hermes.Domain/Entities/News.cs)` rows).

**Rules:**

- An **active** subscription requires a verified email address (**403** otherwise). Paused subscriptions (`isEnabled: false`) can always be saved.
- Each user can have up to **10 subscriptions**, including paused ones (**409** otherwise).
- Each subscription can have up to **24 send times** (**400** otherwise). Seconds are cut off, and times within the same minute count once.

**Unsubscribe link:** every newsletter contains a signed link to `/api/v1/newsletter-subscriptions/unsubscribe`, in the footer and in the `List-Unsubscribe` header. Opening it (`GET`) only shows a confirmation page, because mail scanners open links automatically. `POST` pauses exactly this subscription. The link works without login, does not expire, and needs the same `Unsubscribe:SigningKey` in the API and the worker. For one-click unsubscribe, mail providers also require the mail to be DKIM-signed, including the `List-Unsubscribe` and `List-Unsubscribe-Post` headers. Configure this on the SMTP server.

**List:** `GET /api/v1/users/{userId}/newsletter-subscriptions` accepts these optional query parameters:

- **`q`**: finds subscriptions with a keyword that contains this text (max. 200 characters). Upper and lower case do not matter, also for umlauts. Accents do: `kunst` does not find `Künstliche`. All other characters are taken literally, including `%` and `_`.
- **`category`**: finds subscriptions with this category (name or number). Subscriptions without a category are not included. Can be combined with `q`.
- **`sort`**: `id` (default) or `-id`.
- **`page`** and **`pageSize`**: the maximum page size is `Pagination:MaxPageSize`. A page beyond the last one is empty.
- **`afterId`**: cursor that can be used instead of `page`. Always sorts by ascending id, regardless of `sort`. Start with `0` and continue with `nextAfterId` from the response until it is `null`.

The response contains **`items`** and **`hasNextPage`**, plus **`totalCount`** and **`totalPages`** (with `page`) or **`nextAfterId`** (with `afterId`).

**Live search:** `POST /api/v1/news/preview` accepts the filters `keywords` (max. 200 characters, separated by commas or semicolons), `categories`, `languages`, and `countries`. Not all combinations are possible, see [supported searches](#supported-searches). The result can be an empty list. If the news API does not work or `NewsApi:Key` is missing, the API returns **503** and logs the reason. It waits up to 20 seconds for the news API (`HttpResilience:TotalRequestTimeoutSeconds`, at most 25).

#### Supported searches

NewsAPI.org has two endpoints that support different filters. Hermes chooses the one that fits. If neither does, it returns **400** without using a request:

| Filters | Result |
|---|---|
| A category, the US, or both, optionally with keywords; no language or English | English headlines (`/v2/top-headlines`). If the US is selected, other countries are ignored. |
| Keywords with any other combination of filters | All articles (`/v2/everything`) in the selected language. If no language is selected, the main language of the country is used. Categories are ignored. |
| No keyword and not covered by the first row | **400** `news-keyword-required` |
| Only languages or countries that NewsAPI does not support, e.g. Polish, Japan, or Belgium (no clear main language) | **400** `unsupported-news-filter` |

- **Keywords:** Newsletters and live searches use the same query. An article only needs to match one keyword. A keyword can have several words, e.g. `Deutsche Bahn`. NewsAPI allows 500 characters in total. Hermes counts them after URL encoding and leaves out keywords that would exceed the limit.
- **Languages:** Arabic, Chinese, Dutch, English, French, German, Hebrew, Italian, Norwegian, Portuguese, Russian, Spanish, Swedish, and Urdu.
- **Categories:** Business, entertainment, health, science, sports, and technology. All others use NewsAPI's category "general".
- **Several values:** NewsAPI only accepts one value per filter, so Hermes uses the first supported one.
- **Links and images:** Articles without a complete `http` or `https` link are left out. Images are only used if they are loaded over `https`. Others could run code or be replaced on the way.
- **Subscriptions:** The same rules apply when an active subscription is saved, because its owner would otherwise never get a newsletter. Paused subscriptions can always be saved.

In [demo mode](../../README.md#demo-mode-no-api-key-needed), every search with at least one filter is possible. The articles are made up. They have `isDemo: true` and no link or image, and **clients must mark them**. Demo mode needs no key and has no daily limits.

Otherwise, every new search uses a request to the news API, even if it finds nothing or fails. The API and the worker count these requests together in the `news_api_usage` table. The default limits per day (UTC) are:

- **10** live searches per user
- **30** live searches for all users, so someone with several accounts cannot use up the requests for newsletters
- **100** requests in total, including newsletters

After that, new searches return **429**, and `Retry-After` contains the number of seconds until the limits are reset. Repeating the same search within 10 minutes uses the stored result, which does not count and works even after the limit has been reached. There is also a limit of 30 searches per minute and IP address. You can change all limits except this one (see [Configuration](../../README.md#️-configuration--environment-variables)).

---

### Notification logs

Entity: `[NotificationLog](../Hermes.Domain/Entities/NotificationLog.cs)`. Status/channel enums: `[NotificationStatus](../Hermes.Domain/Enums/NotificationStatus.cs)`, `[DeliveryChannel](../Hermes.Domain/Enums/DeliveryChannel.cs)`.

**Create** (`POST /api/v1/users/{userId}/notification-logs`): body omits `userId` (route + bearer scope the row):

```json
{
  "newsId": null,
  "sentAt": "2026-03-29T13:00:00Z",
  "status": "Pending",
  "channel": "Email",
  "errorMessage": null,
  "retryCount": 0,
  "nextRetryAt": null
}
```

Success body: [`NotificationLogResponse`](../Hermes.Application/DTOs/NotificationLogs/NotificationLogResponse.cs).

*More inline notes:* `[Controllers/NotificationLogsController.cs](Controllers/NotificationLogsController.cs)`.

---

## OpenAPI and documentation

In the **Development** environment, OpenAPI is mapped for discovery tooling. Everywhere else, it is **off by default**. If you turn it on (`OpenApi:MapInProduction`), you must also set `OpenApi:DocumentationApiKey`, or the API does not start. Clients must then send this key in the `X-Hermes-Documentation-Key` header, otherwise they get **404**. Run the API with `ASPNETCORE_ENVIRONMENT=Development` and open `**GET /openapi/v1.json*`* (default document) in a browser or import it into an HTTP client.

Controller XML comments (`<summary>`, `<remarks>`) document individual routes and are the best place to keep examples aligned with code, especially `[AuthController](Controllers/AuthController.cs)` and `[UsersController](Controllers/UsersController.cs)`.

---

## Related configuration files


| Topic                               | File                                                                                         |
| ----------------------------------- | -------------------------------------------------------------------------------------------- |
| DI, JWT, CORS, DB, health, timeouts | `[Hosting/ApiServiceCollectionExtensions.cs](Hosting/ApiServiceCollectionExtensions.cs)`     |
| JWT validation rules                | `[Hosting/JwtAuthenticationExtensions.cs](Hosting/JwtAuthenticationExtensions.cs)`           |
| Middleware order, exception mapping | `[Hosting/ApiApplicationPipelineExtensions.cs](Hosting/ApiApplicationPipelineExtensions.cs)` |
| Base settings                       | `appsettings.json`, `appsettings.Development.json`, `appsettings.Production.json`            |


---

## Automated tests

Automated coverage lives in `**Hermes.UnitTests**` (fast, no Docker) and `**Hermes.IntegrationTests**` (trait `**Integration=Docker**`; **Testcontainers** MySQL + `**WebApplicationFactory`**).

### `Hermes.UnitTests` (selected areas relevant to this API)


| Area                              | Examples                                                                          |
| --------------------------------- | --------------------------------------------------------------------------------- |
| Auth / JWT                        | `AuthTokenServiceTests`, `JwtTokenIssuerTests`, `RefreshTokenHasherTests`         |
| Users / news                      | `UserServiceTests`, `NewsServiceTests`, `UpdateNewsRequestValidatorTests`                 |
| Verification mail pipeline        | `VerificationDigestServiceTests`                                                  |
| HTTP / controllers                | `ControllerUserExtensionsTests`                                                   |
| Notification / digest persistence | `HermesDbContextTests` (notification send window), `NewsletterDigestServiceTests` |

**Blazor WASM (bUnit):** `Hermes.WebFrontend.Client.Tests` — lightweight component checks (for example `HermesBrand`).


### `Hermes.IntegrationTests`


| Suite                 | What it covers                                                                                                                                                                                                                                                         |
| --------------------- | ---------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- |
| **Health**            | `HealthProbeIntegrationTests`: `/health/live`, `/health/ready`, DB probe behaviour                                                                                                                                                                                    |
|                       | `ReadinessProbeFailureIntegrationTests`: readiness when MySQL stops                                                                                                                                                                                                   |
| **Auth**              | `AuthIntegrationTests`: login, refresh, **logout** (single session, revoke all, unknown targeted refresh → **401**), credential validation, JWT bearer rejection (`UsersController` as probe), malformed/expired/forged tokens                                       |
|                       | `LogoutIntegrationTests`: signing out on one or all devices, with replaced tokens, and during a rotation |
|                       | `AuthRefreshConcurrencyIntegrationTests`: the same refresh token at the same time, again shortly afterwards, and again later or after signing out |
|                       | `EndpointSecurityIntegrationTests`: checks every endpoint of the API, so new ones are included: which ones are public, **401** without a token, **403** for other users, and rate limits for all changes |
|                       | `AuthRateLimitingIntegrationTests`: the limit of each policy, **429**, and `Retry-After` |
|                       | `ApiDescriptionIntegrationTests`: who can read the API description in production and staging |
|                       | `PasswordIntegrationTests`: spaces in passwords and the maximum length |
|                       | `AuthDtoContractIntegrationTests`: login/refresh JSON **camelCase** fields expected by the SPA; refresh response must omit `userId`                                                                                                                                         |
|                       | `AuthRefreshConcurrencyIntegrationTests`: parallel refresh with the same token — exactly one **200**, one failure                                                                                                                                                          |
| **Users**             | `UsersCrudIntegrationTests`: anonymous register (duplicate email → **409 Conflict**), profile GET (by id / by email), update, **password change success**, wrong `currentPassword` → **400** + `type`, delete + GET **404**, cross-account **403**, **401**/ **400** samples |
|                       | `PasswordConfirmationIntegrationTests`: changing the email address and deleting the user only with the password |
|                       | `VerificationMailLimitIntegrationTests`: limits for verification e-mails, including parallel requests, e-mail changes, and deleted accounts (delivered to MailHog) |
|                       | `UsersEmailVerificationIntegrationTests`: `POST …/email-verifications` and `POST …/email-verifications/confirmations` (success → **`UserResponse`** / `isEmailVerified`, wrong code / expired → **400**)                                                          |
| **News**              | `NewsCrudIntegrationTests`: create contract (`userId` / `newsId` camelCase), create/list/get/update/delete, cross-user **403**, missing-news **404**, invalid JSON / binding **400**, **401** paths                                                                                                                    |
|                       | `NewsPreviewLimitIntegrationTests`: limits for live searches, including parallel requests, requests reserved for newsletters, repeated searches, and the next day |
|                       | `NewsPreviewResultIntegrationTests`: live searches when the news API fails, does not answer, or finds nothing, and demo mode |
|                       | `NewsFilterIntegrationTests`: supported and unsupported filters for live searches, subscriptions, and newsletters |
| **Errors**            | `RequestTimeoutIntegrationTests`: 504 response when a request exceeds the time limit |
| **Notification logs** | `NotificationLogsIntegrationTests`: `POST …/notification-logs` happy path, extraneous body `userId` ignored, cross-user **403**, **401**/ malformed bearer                                                                                                              |


From the **repository root**:

```bash
dotnet test Hermes.slnx
```

Docker-backed tests only:

```bash
dotnet test Hermes.slnx --filter "Integration=Docker"
```


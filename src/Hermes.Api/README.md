# Hermes API

REST API for user management, JWT-based authentication, newsletter subscriptions, and live searches. JSON property names use **camelCase**. All HTTP routes are prefixed with **`/api/v1/`** (see [API versioning](#api-versioning)). In **Development**, OpenAPI metadata is exposed (see [OpenAPI](#openapi-and-documentation)).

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
- **A new password ends all sessions.** The old password then allows nothing any more, not even in requests that have already checked it. Refreshing returns **401**, and changes that need the password return **400**, as with a wrong password. Access tokens that were already issued stay valid until they expire.

Configuration for signing and validation lives under the `Jwt` section (see `appsettings*.json`). Production secrets should be supplied via environment variables (e.g. `Jwt__SigningKey`), not committed to source control. Except in development, the API does not start with a signing key that was ever published in this repository.

---

## Endpoints overview


| Method   | Path                                                 | Auth | Description                                                                                           |
| -------- | ---------------------------------------------------- | ---- | ----------------------------------------------------------------------------------------------------- |
| `POST`   | `/api/v1/auth/login`                                 | No   | Login with the email address; returns access + refresh tokens                                                                |
| `POST`   | `/api/v1/auth/refresh`                               | No   | Rotate refresh token for new access + refresh                                                         |
| `POST`   | `/api/v1/auth/logout`                                | Yes  | End one session (with its refresh token) or the sessions on all devices (without a token)             |
| `POST`   | `/api/v1/auth/password-reset-mails`                  | No   | "Forgot password": queue a mail with a link for a new password; **202** for every address             |
| `POST`   | `/api/v1/auth/password-resets`                       | No   | Set a new password with `userId` and `token` from the link; ends all sessions                         |
| `POST`   | `/api/v1/users`                                      | No   | Register a new user                                                                                   |
| `PUT`    | `/api/v1/users/{id}`                                 | Yes  | Update user; a new email address or password needs `currentPassword`                                  |
| `PUT`    | `/api/v1/users/{id}/time-zone`                       | Yes  | Change the time zone of the send times (`timeZone`, IANA name) and plan the newsletters again          |
| `POST`   | `/api/v1/users/{id}/email-verifications`             | Yes  | Queue verification e-mail for the authenticated user id (ownership checked, limited)                   |
| `POST`   | `/api/v1/users/{id}/email-verifications/confirmations` | Yes | Submit six-digit e-mail verification code (`userId` + `code` in body)                                |
| `GET`    | `/api/v1/users/{id}`                                 | Yes  | Get user by id                                                                                        |
| `GET`    | `/api/v1/users?email={email}`                        | Yes  | Get the signed-in user by email (URL-encode `@` as `%40`), **404** for all other addresses |
| `POST`   | `/api/v1/users/{id}/deletions`                       | Yes  | Delete user and all their data; needs `currentPassword`                                               |
| `GET`    | `/api/v1/users/{id}/authenticator`                   | Yes  | Whether two-factor sign-in is on, and how many recovery codes are left                                |
| `POST`   | `/api/v1/users/{id}/authenticator/setups`            | Yes  | Start setting up an authenticator app (`currentPassword`); returns `secret` and `uri` for a QR code   |
| `POST`   | `/api/v1/users/{id}/authenticator/activations`       | Yes  | Turn on two-factor sign-in with the first `code` from the app; returns 10 recovery codes              |
| `POST`   | `/api/v1/users/{id}/authenticator/deactivations`     | Yes  | Turn off two-factor sign-in (`currentPassword` and `code`)                                            |
| `POST`   | `/api/v1/users/{id}/authenticator/recovery-codes`    | Yes  | Replace all recovery codes (`currentPassword` and `code`)                                             |
| `GET`    | `/api/v1/users/{userId}/newsletter-subscriptions`    | Yes  | Paged list (`page`, `pageSize`, `afterId`, `sort`, `q`, `category`), see notes below                  |
| `GET`    | `/api/v1/users/{userId}/newsletter-subscriptions/{newsId}` | Yes | Get one subscription                                                                             |
| `POST`   | `/api/v1/users/{userId}/newsletter-subscriptions`    | Yes  | Create a subscription                                                                                 |
| `PUT`    | `/api/v1/users/{userId}/newsletter-subscriptions/{newsId}` | Yes | Replace all settings of a subscription, see below                                                                            |
| `PATCH`  | `/api/v1/users/{userId}/newsletter-subscriptions/{newsId}` | Yes | Turn a subscription on or off |
| `DELETE` | `/api/v1/users/{userId}/newsletter-subscriptions/{newsId}` | Yes | Delete one subscription                                                                          |
| `DELETE` | `/api/v1/users/{userId}/newsletter-subscriptions`    | Yes  | Delete all subscriptions of the user                                                                  |
| `GET`    | `/api/v1/users/{userId}/newsletter-subscriptions/{newsId}/deliveries` | Yes | Delivery history of a subscription (`page`, `pageSize`), latest first, see notes below |
| `GET`    | `/api/v1/users/{userId}/newsletter-subscriptions/{newsId}/preview` | Yes | What the newsletter would contain now; same daily limit as the live search |
| `POST`   | `/api/v1/news/preview`                               | Yes  | Live search with a daily limit (`keywords`, `categories`, `languages`, `countries`), see notes below |
| `GET`    | `/api/v1/newsletter-subscriptions/unsubscribe`       | No   | HTML confirmation page for the unsubscribe link (`token`); changes nothing                            |
| `POST`   | `/api/v1/newsletter-subscriptions/unsubscribe`       | No   | Unsubscribes (`token`), also as one-click request from mail clients (RFC 8058)                        |


**Health (no auth):** `GET /health/live` (liveness), `GET /health/ready` (readiness, includes database).

---

## Errors

- **All errors** have a body with `application/problem+json` and a `traceId`, e.g. `00-<trace ID>-<span ID>-00`. All log entries of the request contain the same trace ID.
- Invalid values return **400** (`ValidationProblemDetails`), and `errors` contains the reasons for each field.
- Requests can have at most **64 KB**. Larger ones return **413** with a problem body.
- Resources of other users look like missing ones (**404**), e.g. subscriptions on your own route or `GET /api/v1/users?email=…`. Only routes of another user return **403**.
- Errors of the domain return **400**, **403**, **404**, **409**, etc. (see [`ApiProblemResultExtensions`](Http/ApiProblemResultExtensions.cs) and [`GlobalExceptionHandler`](Middleware/GlobalExceptionHandler.cs)).
- Unexpected errors return **500** with a generic problem body (no exception message in production-oriented responses).
- Requests that take longer than 30 seconds are canceled and return **504** with a problem body.
- **`X-Correlation-Id`:** every response contains this ID, and all log entries and jobs of the request use it. By default, each line in the log ends with this ID and the trace ID. Clients can send their own one (or `X-Request-Id`), with 1 to 64 letters, digits, `-`, `_`, or `.`. Anything else is replaced.

**Typed problems (RFC 7807 `type`)**: clients can branch on `type` in the JSON body:


| Situation                                                                | HTTP    | `type` (constants: `HermesProblemTypeConstants`)    |
| ------------------------------------------------------------------------ | ------- | ----------------------------------------------------- |
| Wrong `currentPassword` when changing the email address or password, or deleting the user | **400** | `https://hermes.dev/problems/wrong-current-password`  |
| Registering or changing to an email address that another user already has | **409** | `https://hermes.dev/problems/email-already-exists` |
| Requesting a verification code for an address that is already verified | **409** | `https://hermes.dev/problems/email-already-verified` |
| Saving an **active** subscription without a verified email address       | **403** | `https://hermes.dev/problems/email-not-verified`      |
| Creating more than 10 subscriptions                                      | **409** | `https://hermes.dev/problems/subscription-limit-reached` |
| Requesting another verification e-mail too soon or too often (see `Retry-After`) | **429** | `https://hermes.dev/problems/verification-mail-limit-reached` |
| Starting a live search after the daily limit has been reached (see `Retry-After`) | **429** | `https://hermes.dev/problems/news-preview-limit-reached` |
| Live search or active subscription that needs a keyword (see [supported searches](#supported-searches)) | **400** | `https://hermes.dev/problems/news-keyword-required` |
| Live search or active subscription with unsupported languages or countries | **400** | `https://hermes.dev/problems/unsupported-news-filter` |
| Starting a live search while the news API does not work or its key is missing | **503** | `https://hermes.dev/problems/news-search-unavailable` |
| A link for a new password that is wrong, expired, already used, or replaced by a newer one | **400** | `https://hermes.dev/problems/password-reset-link-invalid` |
| Signing in with the right password but without the code of two-factor sign-in | **401** | `https://hermes.dev/problems/two-factor-required` |
| A two-factor code that is wrong, too old, or already used | **400** | `https://hermes.dev/problems/invalid-two-factor-code` |
| Too many wrong two-factor codes in a row (see `Retry-After`) | **429** | `https://hermes.dev/problems/two-factor-locked` |
| Setting up two-factor sign-in although it is already on | **409** | `https://hermes.dev/problems/authenticator-already-enabled` |
| Turning on two-factor sign-in without starting the setup, or changing it while it is off | **409** | `https://hermes.dev/problems/authenticator-not-enabled` |
| Verification code wrong or expired                                       | **400** | *(no stable `type`; use status + `title`/`detail`)*   |


All texts are English and written for developers. The app shows its own messages in German or English instead (`ApiResponseReader`), so **new types also need a message there**.

---

## JSON request and response shapes

The sections below show typical requests and responses. The linked C# types contain all properties. [`docs/api/postman-examples`](../../docs/api/postman-examples) contains one example for each endpoint, e.g. for Postman. `ApiDocumentationTests` compares these examples, the table of endpoints, and the problem types with the real API. `DocumentationTests` checks all links. So if a test fails, update the documentation.

### Auth

**Login**: request [`LoginRequestDto`](../Hermes.Application/DTOs/Login/LoginRequestDto.cs).

```json
{
  "email": "user@example.com",
  "password": "your-plain-password"
}
```

Users with **two-factor sign-in** also send `"twoFactorCode"`: the current 6-digit code of their authenticator app or one of their recovery codes (e.g. `ABCD-EFGH-IJKL-MNOP`, dashes and small letters are fine). The code is only checked after the password was right. Without it, the API answers **401** with the type `two-factor-required` and issues no tokens; the client then asks for the code and sends all three again. A wrong, too old, or already used code returns **400** (`invalid-two-factor-code`); after 5 wrong codes in a row, codes are not checked for 15 minutes (**429**, `two-factor-locked`, with `Retry-After`).

**Login**: response [`LoginResponseDto`](../Hermes.Application/DTOs/Login/LoginResponseDto.cs):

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

**Refresh**: request [`RefreshRequestDto`](../Hermes.Application/DTOs/Login/RefreshRequestDto.cs).

```json
{
  "refreshToken": "<opaque-refresh-token>"
}
```

**Refresh**: response [`RefreshResponseDto`](../Hermes.Application/DTOs/Login/RefreshResponseDto.cs):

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

**Logout**: body [`LogoutRequestDto`](../Hermes.Application/DTOs/Login/LogoutRequestDto.cs), optional. Requires `Authorization: Bearer`.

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

---

### Users

Registering, getting a user, updating a profile, and confirming a code return [`UserResponseDto`](../Hermes.Application/DTOs/User/UserResponseDto.cs).

**Register** (`POST /api/v1/users`): request [`RegisterUserRequestDto`](../Hermes.Application/DTOs/User/RegisterUserRequestDto.cs). The password is hashed with BCrypt (work factor 12). Older hashes are replaced when their users sign in. Unknown properties are ignored.

```json
{
  "name": "Max Mustermann",
  "email": "max@example.com",
  "password": "plain-password-here",
  "timeZone": "Europe/Berlin"
}
```

**Time zone:** the send times of the newsletters and the dates in mails apply in the time zone of the user. `timeZone` is an IANA name, e.g. `Europe/Berlin` or `America/New_York` (**400** for unknown names and Windows names such as `W. Europe Standard Time`). It is optional when registering; the website sends the one of the browser. Users without one, e.g. older accounts, get the time zone of the server (`Newsletter:TimeZoneId`), and responses always contain the time zone that applies. `PUT /api/v1/users/{id}/time-zone` with `{ "timeZone": "America/New_York" }` changes it and plans the next newsletter of each subscription again, in the same transaction. A newsletter that is already due is still sent. The response contains the profile.

**Email addresses** can have up to 254 characters, because longer ones cannot receive mails. For new accounts and changed addresses, it must also be possible to send mails to the address, and they must arrive at exactly this address (`Email.CanBeUsed`). Otherwise, the response is **400**. For example, `max muster@example.com` is a typo, and mails to `max@example.com (text)` or `max@example.com.` arrive at `max@example.com`. Letters of all languages are allowed. Accounts that already use a rejected address still work. Capital letters make no difference, but accents do: `info@muller.example` and `info@müller.example` can belong to different users.

**Rules for new passwords** (when registering, changing them, and with a link from a mail): at least 8 characters, not only spaces, and at most **72 bytes** in UTF-8. An umlaut has two bytes, most emojis have four. BCrypt would ignore everything after that, so any ending would be accepted when signing in. Passwords are always used exactly as entered, including spaces at the start and end. Existing passwords keep working.

**Update** (`PUT /api/v1/users/{id}`): request [`UserProfileUpdateRequestDto`](../Hermes.Application/DTOs/User/UserProfileUpdateRequestDto.cs). The response contains the saved profile. Omit `newPassword` (or send empty) to keep the existing password. **A new email address or password needs `currentPassword`**, because both are needed to sign in. Otherwise, somebody else, e.g. at an unlocked computer, could lock the user out. The same address with other capital letters is not a new one. At most **8 requests per minute** and IP address are possible, as when signing in.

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

If the **e-mail address changes**, `isEmailVerified` is `false` until the user verifies the new one. A code sent to the old address can no longer be used, and no newsletters are sent until the new address is verified.

**Two-factor sign-in** (`/api/v1/users/{id}/authenticator`): with an authenticator app (TOTP, RFC 6238: 6 digits, 30 seconds, SHA-1, which all apps support).

1. `POST …/setups` with `{ "currentPassword": "…" }` returns `{ "secret": "<Base32>", "uri": "otpauth://totp/Hermes:…" }`. The app reads the `uri` from a QR code, or the user types in the `secret`. Signing in needs no code yet. Starting again replaces the secret.
2. `POST …/activations` with `{ "code": "123456" }` checks the first code and turns it on. The response `{ "recoveryCodes": [ … ] }` contains 10 codes, which each work once instead of a code from the app. They are only shown this one time.
3. `POST …/deactivations` with `{ "currentPassword": "…", "code": "…" }` turns it off (**204**). `POST …/recovery-codes` with the same body returns 10 new recovery codes and makes the old ones invalid. `GET …` returns `{ "isEnabled": true, "recoveryCodesLeft": 9 }`.

Each code works only once, also when two requests use it at the same moment, and codes of the period before and after the current one are accepted as well. Wrong codes count as when signing in. The secret is stored encrypted (AES-GCM, with a key derived from `Unsubscribe:SigningKey`) and only works for its user. Recovery codes are stored as hashes. If `Unsubscribe:SigningKey` changes, the codes of the apps stop working, but the recovery codes still work: users sign in with one and set up the app again.

**Delete** (`POST /api/v1/users/{id}/deletions`): request [`DeleteUserRequestDto`](../Hermes.Application/DTOs/User/DeleteUserRequestDto.cs). Deletes the user and all their data, also with a limit of 8 requests per minute. This is not a `DELETE` request, because these should not have a body. Success: **204 No Content**.

```json
{
  "currentPassword": "Secret_1!"
}
```

**Get user**: response:

```json
{
  "name": "Max Mustermann",
  "email": "max@example.com",
  "userId": 1,
  "isEmailVerified": true
}
```

**E-mail verification**: send a code to the user's address:

`POST /api/v1/users/1/email-verifications` → **202** with [`SendVerificationMailResponseDto`](../Hermes.Application/DTOs/User/SendVerificationMailResponseDto.cs) `{ "userId": 1, "email": "max@example.com" }`. The worker then sends the e-mail with a code that is valid for 15 minutes. If the address is already verified, the response is **409** (`email-already-verified`), and no e-mail is sent.

Only a hash of the code is stored. It also depends on the user and on a secret key (derived from `Unsubscribe:SigningKey`). So nobody can find out the code with the database alone, although there are only 1,000,000 codes. If the worker has to repeat a job, e.g. after a crash, it sends a new code. Only the latest code is valid, and the e-mail says so.

To prevent spam, verification e-mails are limited to **one every 60 seconds and 10 in 24 hours, per user and per address**. Addresses share this limit if they only differ in dots or the part after `+` in front of the `@`, because many providers deliver their mails to the same mailbox. This also applies to both spellings of an international domain, e.g. `müller.example` and `xn--mller-kva.example`. All of them can still belong to different users. This includes the e-mails sent after registration and after an e-mail change, and deleting the account does not reset the limit. If it is reached, this endpoint returns **429** with a `Retry-After` header (in seconds, also readable by the browser). A registration or e-mail change still succeeds, but no e-mail is sent. E-mails that could not be sent do not count. They do not contain the name of the account. Otherwise, anybody could register with the address of somebody else and send them a text with a link as the name.

Confirm code (`POST /api/v1/users/1/email-verifications/confirmations`): request [`UserVerificationCodeRequestDto`](../Hermes.Application/DTOs/User/UserVerificationCodeRequestDto.cs):

```json
{
  "userId": 1,
  "code": 123456
}
```

→ **200** when the code matches and is not expired (includes updated `isEmailVerified`). **400** when the code is wrong or expired (problem body without a stable `type`).


**Forgot password**: request a link for a new password without signing in:

`POST /api/v1/auth/password-reset-mails` with `{ "email": "max@example.com" }` → **202** for every valid address, with or without an account, so nobody learns which ones exist. The API queues the same job in both cases. If there is an account, the worker sends a mail with a link to `/reset-password#user={id}&token={token}`. The token has 32 random bytes in Base64Url (43 characters). It is behind `#`, so browsers never send it to a server. Only an HMAC is stored (key derived from `Unsubscribe:SigningKey`). The link works once, for 60 minutes, and only from the newest mail. These mails have their own limit (one every 60 seconds and 10 in 24 hours, per user and per address), so they do not block verification codes. If it is reached, no mail is sent, but the answer stays **202**. The endpoint allows 5 requests per minute and IP address.

`POST /api/v1/auth/password-resets` with [`PasswordResetRequestDto`](../Hermes.Application/DTOs/Login/PasswordResetRequestDto.cs) `{ "userId": 1, "token": "…", "newPassword": "…" }` → **204**. The password must follow the rules below. It ends all sessions, and the address counts as verified, because the link arrived there. If the link is wrong, expired, already used, or replaced by a newer one, the answer is **400** with the type `password-reset-link-invalid`. Two requests with the same link cannot both succeed. The endpoint allows 10 requests per minute and IP address.

---

### Newsletters and live searches

Entity: [`NewsletterSubscription`](../Hermes.Domain/Entities/NewsletterSubscription.cs). Enums: [`NewsCategory`](../Hermes.Domain/Enums/NewsCategory.cs), [`Language`](../Hermes.Domain/Enums/Language.cs), [`Country`](../Hermes.Domain/Enums/Country.cs), [`Weekdays`](../Hermes.Domain/Enums/Weekdays.cs).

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

**Create**: response [`CreateNewsletterSubscriptionResponseDto`](../Hermes.Application/DTOs/NewsletterSubscription/CreateNewsletterSubscriptionResponseDto.cs):

```json
{
  "userId": 1,
  "subscriptionId": 42
}
```

**Update** (`PUT /api/v1/users/{userId}/newsletter-subscriptions/{newsId}`): same editable fields as create, plus `id` (required, greater than 0). The subscription is selected by the id in the URL. This **replaces all settings**: filters that are left out are removed, and `sendOnWeekdays` and `sendAtTimes` are required. Only `isEnabled` is optional. If it is left out, the subscription stays active or paused.

**Turn on or off** (`PATCH /api/v1/users/{userId}/newsletter-subscriptions/{newsId}`): `{ "isEnabled": false }` pauses a subscription, and `true` turns it on again. Nothing else changes. `isEnabled` is required (**400** otherwise).

**List / get**: each subscription is a [`NewsletterSubscriptionResponseDto`](../Hermes.Application/DTOs/NewsletterSubscription/NewsletterSubscriptionResponseDto.cs). **`nextDeliveryUtc`** says when the next newsletter is due, in UTC (e.g. `"2026-12-07T08:00:00Z"`), and is `null` while the subscription is paused. The send times apply in the time zone `Newsletter:TimeZoneId` (default `Europe/Berlin`), also when summer time begins or ends.

**Delivery history** (`GET /api/v1/users/{userId}/newsletter-subscriptions/{newsId}/deliveries?page=1&pageSize=20`): one [`NewsletterDeliveryResponseDto`](../Hermes.Application/DTOs/NewsletterSubscription/NewsletterDeliveryResponseDto.cs) per planned delivery, the latest first, with `hasNextPage` for older ones. `status` is `Sent`, `Skipped` (nothing to send: no matching articles, the subscription was paused, or the address was not verified), `Failed` (after all attempts), or `Pending` (running, or waiting for another attempt). `failedAttempts` counts the attempts that failed. The reasons of failures are not shown, because they can contain details of the mail server. The worker deletes entries after 90 days. Times are in UTC.

**Preview** (`GET /api/v1/users/{userId}/newsletter-subscriptions/{newsId}/preview`): returns the `subject` and the `articles` that the newsletter would contain if it were sent now. The articles are chosen in exactly the same way: with the filters of the subscription, without duplicates, at most 5, with texts of at most 150 characters. If `articles` is empty, no mail would be sent. It also works for paused subscriptions. Each preview counts as a live search, so it has the same limits and problems as `POST /api/v1/news/preview` (**400** for filters the news API cannot answer, **429**, **503**), and the same cache.

**Rules:**

- An **active** subscription requires a verified email address (**403** otherwise). Paused subscriptions (`isEnabled: false`) can always be saved.
- Each user can have up to **10 subscriptions**, including paused ones (**409** otherwise).
- Changes to the same subscription run one after another, so none of them gets lost, e.g. if somebody unsubscribes while the form is being saved.
- A newsletter that is already due is still sent if you change anything except for its schedule.
- Each subscription can have up to **24 send times** (**400** otherwise). Seconds are cut off, and times within the same minute count once.
- `keywords` can have up to **20 values** with up to 100 characters each. `category`, `languages`, `countries`, and `sendOnWeekdays` can have at most as many values as there are, e.g. 7 weekdays (**400** otherwise). Duplicates are removed.

**Unsubscribe link:** every newsletter contains a signed link to `/api/v1/newsletter-subscriptions/unsubscribe`, in the footer and in the `List-Unsubscribe` header. Opening it (`GET`) only shows a confirmation page, because mail scanners open links automatically. `POST` pauses exactly this subscription. The link works without login, does not expire, and needs the same `Unsubscribe:SigningKey` in the API and the worker. For one-click unsubscribe, mail providers also require the mail to be DKIM-signed, including the `List-Unsubscribe` and `List-Unsubscribe-Post` headers. Configure this on the SMTP server.

**List:** `GET /api/v1/users/{userId}/newsletter-subscriptions` accepts these optional query parameters:

- **`q`**: finds subscriptions with a keyword that contains this text (max. 200 characters). Upper and lower case do not matter, also for umlauts. Accents do: `kunst` does not find `Künstliche`. All other characters are taken literally, including `%` and `_`.
- **`category`**: finds subscriptions with this category (name or number). Subscriptions without a category are not included. Can be combined with `q`.
- **`sort`**: `id` (default) or `-id`.
- **`page`** and **`pageSize`**: the maximum page size is `Pagination:MaxPageSize`. A page beyond the last one is empty.
- **`afterId`**: cursor that can be used instead of `page`. Only works with ascending ids, so `sort=-id` returns **400**. Start with `0` and continue with `nextAfterId` from the response until it is `null`.

The response contains **`items`** and **`hasNextPage`**, plus **`totalCount`** and **`totalPages`** (with `page`) or **`nextAfterId`** (with `afterId`).

**Live search:** `POST /api/v1/news/preview` accepts the filters `keywords` (max. 200 characters, separated by commas or semicolons), `categories`, `languages`, and `countries`. Not all combinations are possible, see [supported searches](#supported-searches). The result can be an empty list. If the news API does not work or `NewsApi:Key` is missing, the API returns **503** and logs the reason. It waits up to 20 seconds for the news API (`HttpResilience:TotalRequestTimeoutSeconds`, at most 25).

#### Supported searches

NewsAPI.org has two endpoints that support different filters. Hermes chooses the one that fits. If neither does, it returns **400** without using a request:

| Filters | Result |
|---|---|
| A category, the US, or both, optionally with keywords; no language or English | English headlines (`/v2/top-headlines`). If the US is selected, other countries are ignored. |
| Keywords with any other combination of filters | All articles (`/v2/everything`) in the selected language. If no language is selected, the main language of the country is used. Categories are ignored. |
| Only German as the language and no other filter | The latest articles (`/v2/everything`) of `tagesschau.de`, `spiegel.de`, `zeit.de`, `n-tv.de`, and `welt.de` |
| Only English as the language and no other filter | The latest English headlines of the US (`/v2/top-headlines`) |
| No keyword and not covered by the other rows | **400** `news-keyword-required` |
| Only languages or countries that NewsAPI does not support, e.g. Polish, Japan, or Belgium (no clear main language) | **400** `unsupported-news-filter` |

- **Keywords:** Newsletters and live searches use the same query. An article only needs to match one keyword. A keyword can have several words, e.g. `Deutsche Bahn`. NewsAPI allows 500 characters in total. Hermes counts them after URL encoding and leaves out keywords that would exceed the limit.
- **Latest news:** The live feed starts with one language and no other filter. The API reuses this result for all users for an hour (`NewsApi:LatestNewsCacheMinutes`). It only counts towards the limit of all live searches, not towards the one of the user. With a free key, NewsAPI only returns German articles that are at least 24 hours old.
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

After that, new searches return **429**, and `Retry-After` contains the number of seconds until the limits are reset. Repeating the same search within 10 minutes uses the stored result, which does not count and works even after the limit has been reached. There is also a limit of 30 searches per minute and IP address. You can change all limits except this one (see [Configuration](../../README.md#configuration--environment-variables)).

---

## OpenAPI and documentation

In the **Development** environment, OpenAPI is mapped for discovery tooling. Everywhere else, it is **off by default**. If you turn it on (`OpenApi:MapInProduction`), you must also set `OpenApi:DocumentationApiKey`, or the API does not start. Clients must then send this key in the `X-Hermes-Documentation-Key` header, otherwise they get **404**. Run the API with `ASPNETCORE_ENVIRONMENT=Development` and open **`/openapi/v1.json`** in a browser or import it into an HTTP client.

[`docs/api/openapi.json`](../../docs/api/openapi.json) contains the same description, so you do not have to start the API. Tests keep both correct:

- `ApiDocumentationTests` compares the file with the description that the API offers. The example requests must match it, too.
- All integration tests compare **each response** with the file: its status code, format, and content. If something differs, the request of the test fails (`ApiDescriptionCheck`).

If you change the API on purpose, update the file and check the differences before you commit it:

```powershell
$env:HERMES_UPDATE_API_DESCRIPTION = "true"
dotnet test tests/Hermes.UnitTests --filter FullyQualifiedName~Description_Should_BeUpToDate
Remove-Item Env:HERMES_UPDATE_API_DESCRIPTION
```

Each action declares its successful responses and its own errors with `ProducesResponseType`. `ErrorResponseTransformer` adds common errors such as **401** and **429**.

The XML comments of the [controllers](Controllers) describe each endpoint.

---

## Hangfire dashboard

The dashboard at **`/hangfire`** shows the jobs of the API and the worker, because both use the same storage: scheduled, running, failed, and recurring jobs, and the running workers. It can also start, delete, or repeat jobs, unless `HangfireDashboard:ReadOnly` is on.

![The recurring jobs of the worker in the Hangfire dashboard.](../../docs/assets/screenshots/HangfireDashboard.png)

- In the **Development** environment, it is available from this computer without a password.
- Everywhere else, it is **off** until `HangfireDashboard:Password` is set (at least 16 characters, or the API does not start). Then the browser asks for the user name (`HangfireDashboard:UserName`, default `admin`) and the password (HTTP Basic authentication). Use HTTPS, because the browser sends the password with every request.
- Each action needs a token from the page. Otherwise, another website could start or delete jobs, because browsers send the password automatically (CSRF).
- The dashboard does not show the address of the database. Like the sign-in, it has a rate limit: **120 requests per minute and IP address**, which also slows down guessing the password.

Tests: `HangfireDashboardIntegrationTests` (real storage in MySQL) and `HangfireDashboardAccessTests`.

---

## Start of the API

[`Program.cs`](Program.cs) lists everything that the API installs, one line per topic. The code behind it is in [`Hosting`](Hosting):

| Folder | Content |
| --- | --- |
| [`DependencyInjection`](Hosting/DependencyInjection) | Adds services. Each file covers one topic and contains one method `AddHermes...`, which `Program.cs` calls, e.g. `AddHermesCors`. |
| [`Pipeline`](Hosting/Pipeline) | Uses the services after the API was built: the order of the middleware (`UseHermesMiddleware`) and the endpoints (`MapHermes...`). |
| [`Support`](Hosting/Support) | Helpers for the other two folders, sorted by topic. `Program.cs` never calls them. |

The files that you probably look for:

| Topic | File |
| --- | --- |
| JWT validation rules | [`AuthenticationServiceCollectionExtensions.cs`](Hosting/DependencyInjection/AuthenticationServiceCollectionExtensions.cs) |
| Rate limits | [`RateLimits.cs`](Hosting/Support/RateLimiting/RateLimits.cs) |
| Middleware order | [`MiddlewarePipelineExtensions.cs`](Hosting/Pipeline/MiddlewarePipelineExtensions.cs) |
| Exceptions | [`GlobalExceptionHandler.cs`](Middleware/GlobalExceptionHandler.cs) |
| Base settings | `appsettings.json`, `appsettings.Development.json`, `appsettings.Production.json` |


---

## Automated tests

The tests of the API are in **`Hermes.UnitTests`** (fast, without Docker) and **`Hermes.IntegrationTests`** (real API and MySQL in Docker, marked with `Integration=Docker`).

### `Hermes.UnitTests` (selected areas relevant to this API)


| Area                              | Examples                                                                          |
| --------------------------------- | --------------------------------------------------------------------------------- |
| Auth / JWT                        | `AuthTokenServiceTests`, `JwtTokenIssuerTests`, `RefreshTokenHasherTests`         |
| Users / newsletters               | `UserServiceTests`, `NewsletterSubscriptionServiceTests`, `UpdateNewsletterSubscriptionRequestValidatorTests` |
| Verification mail pipeline        | `VerificationDigestServiceTests`                                                  |
| HTTP / controllers                | `ControllerUserExtensionsTests`                                                   |
| Documentation                     | `ApiDocumentationTests`, `DocumentationTests`                                     |
| Newsletter delivery               | `NewsletterDigestServiceTests`                                                    |


### `Hermes.IntegrationTests`


| Suite                 | What it covers                                                                                                                                                                                                                                                         |
| --------------------- | ---------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- |
| **Health**            | `HealthProbeIntegrationTests`: `/health/live`, `/health/ready`, DB probe behaviour                                                                                                                                                                                    |
|                       | `ReadinessProbeFailureIntegrationTests`: readiness when MySQL stops                                                                                                                                                                                                   |
| **Auth**              | `AuthIntegrationTests`: login, refresh, **logout** (single session, revoke all, unknown targeted refresh → **401**), credential validation, JWT bearer rejection (`UsersController` as probe), malformed/expired/forged tokens                                       |
|                       | `LogoutIntegrationTests`: signing out on one or all devices, with replaced tokens, and during a rotation |
|                       | `AuthRefreshConcurrencyIntegrationTests`: the same refresh token at the same time, again shortly afterwards, and again later or after signing out |
|                       | `EndpointSecurityIntegrationTests`: checks every endpoint of the API, so new ones are included: which ones are public, **401** without a token, **403** for other users, rate limits for all changes, and no changes to the log of deliveries |
|                       | `AuthRateLimitingIntegrationTests`: the limit of each policy, **429**, and `Retry-After` |
|                       | `ApiDescriptionIntegrationTests`: who can read the API description in production and staging |
|                       | `PasswordIntegrationTests`: spaces in passwords and the maximum length |
|                       | `AuthDtoContractIntegrationTests`: login/refresh JSON **camelCase** fields expected by the SPA; refresh response must omit `userId`                                                                                                                                         |
| **Users**             | `UsersCrudIntegrationTests`: anonymous register (duplicate email → **409 Conflict**), profile GET (by id / by email), update, **password change success**, wrong `currentPassword` → **400** + `type`, delete + GET **404**, cross-account **403**, **401**/ **400** samples |
|                       | `PasswordConfirmationIntegrationTests`: changing the email address and deleting the user only with the password |
|                       | `VerificationMailLimitIntegrationTests`: limits for verification e-mails, including parallel requests, e-mail changes, and deleted accounts, and that they do not contain the name (delivered to MailHog) |
|                       | `UsersEmailVerificationIntegrationTests`: `POST …/email-verifications` and `POST …/email-verifications/confirmations` (success → `isEmailVerified`, wrong, expired, or badly stored code → **400**, verified address → **409**)                                                          |
| **News**              | `NewsCrudIntegrationTests`: create contract (`userId` / `subscriptionId` camelCase), create/list/get/update/delete, cross-user **403**, missing-news **404**, invalid JSON / binding **400**, **401** paths                                                                                                                    |
|                       | `NewsPreviewLimitIntegrationTests`: limits for live searches, including parallel requests, requests reserved for newsletters, repeated searches, and the next day |
|                       | `NewsPreviewResultIntegrationTests`: live searches when the news API fails, does not answer, or finds nothing, and demo mode |
|                       | `NewsFilterIntegrationTests`: supported and unsupported filters for live searches, subscriptions, and newsletters |
| **Errors**            | `RequestTimeoutIntegrationTests`: 504 response when a request exceeds the time limit |


From the **repository root**:

```bash
dotnet test Hermes.slnx
```

Docker-backed tests only:

```bash
dotnet test Hermes.slnx --filter "Integration=Docker"
```


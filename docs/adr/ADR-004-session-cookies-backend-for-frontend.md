# ADR-004: Session Cookies on the Website (Backend for Frontend)

## Status
**Accepted**

## Context
The app used to store its access and refresh token in the browser (`localStorage`). This had several disadvantages:
- **Theft**: Every script in the page could read the tokens. With a single XSS vulnerability, attackers could have used the account from their own computer until the refresh token expired.
- **Several tabs**: Each tab had its own copy of the tokens, but each refresh token can only be used once. So two tabs could end each other's session.
- **Rejected tokens**: The app only renewed an access token after it had expired. If the API rejected it earlier, e.g. because of a new signing key, users only saw errors.

The website already forwards all API requests (`/api`), so it can also add the access token.

## Decision
The website manages the session. [RFC 10017](https://www.rfc-editor.org/rfc/rfc10017.html#section-6.1) calls this pattern *Backend for Frontend*. The API does not change and still expects the access token in the `Authorization` header.
1. **Cookies**: Both tokens are in cookies with `HttpOnly`, `SameSite=Strict`, the path `/`, and no domain, so no script can read them. With HTTPS, they also have `Secure` and the prefix `__Host-Http-`. In browsers that support this prefix, neither scripts nor subdomains can set such cookies.
2. **Endpoints**: The app signs in and out at `/session` and asks there who is signed in. The responses never contain tokens.
3. **API requests**: The website adds the access token and renews it shortly before it expires. Requests at the same time share one renewal. The session only ends if the API rejects the refresh token, not because of an outage.
4. **Other websites (CSRF)**: The website only uses the session for requests with the header `X-Hermes-App`. For requests from other websites with this header, browsers first ask for permission (CORS), which the website never gives. `SameSite` alone would not be enough, because subdomains and other ports [count as the same site](https://web.dev/articles/same-site-same-origin).
5. **Caches**: Responses to these requests have `Cache-Control: no-store`. By default, shared caches must not store the response to a request with an [`Authorization` header](https://www.rfc-editor.org/rfc/rfc9111.html#section-3.5), but browsers no longer send this header.

## Alternatives
- **Tokens on the server, only an ID in the cookie**: The browser would not get any tokens. But all instances of the website would need a shared store, e.g. Redis. If its data got lost, everyone would be signed out.
- **Encrypted cookies**: RFC 10017 recommends this, so the tokens are not stored in plain text on the user's computer. However, a stolen cookie could still be used, and in Hermes, it allows exactly as much as the tokens themselves. In return, the website would need permanent keys, and if these got lost, everyone would be signed out. This should be reconsidered if other systems ever accept the tokens as well.

## Consequences
- **Positive**:
  - Scripts cannot steal the tokens, all tabs share one session, and rejected access tokens are replaced automatically.
  - The website still needs no database or cache, so several instances can run at the same time.
- **Negative**:
  - As long as a malicious script runs in the page, it can still send requests for the user. So the Content-Security-Policy is still important.
  - If a proxy handles HTTPS, the website must trust it (`ForwardedHeaders`). Otherwise, it does not know about HTTPS, and the cookies have neither `Secure` nor the prefix.
  - Without HTTPS, the tokens are sent unencrypted, just like the password. This is only acceptable on your own computer.

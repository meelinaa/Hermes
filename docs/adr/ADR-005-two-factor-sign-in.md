# ADR-005: Two-Factor Sign-In with Authenticator Apps

## Status
**Accepted**

## Context
Signing in only needed the email address and the password. Whoever knew the password, e.g. from a leak of another website,
could use the account. The review of the project listed the missing second factor as a weakness. It should not depend on mails,
because the mailbox is often protected by the same password.

## Decision
1. **TOTP** ([RFC 6238](https://www.rfc-editor.org/rfc/rfc6238)): 6 digits, 30 seconds, HMAC-SHA1, a secret of 160 bits. Every
   authenticator app supports these settings, other ones not reliably. The algorithm has about 30 lines
   (`Hermes.Domain/Services/Totp.cs`) and is tested with the values of the RFC, so no package is needed for it. Codes of the
   period before and after the current one are accepted, because clocks and typing are not exact.
2. **Order**: The code is only checked after the password was right. Without a code, the API answers **401** with the type
   `two-factor-required` and issues no tokens. The client then asks for the code and sends all three again, so the API needs no
   state between the two steps.
3. **Each code once**: The period of the last accepted code is stored, and older codes are rejected. Every change of the
   two-factor state is only saved if the column `AuthenticatorVersion` still has the value that was read (one `UPDATE … WHERE
   AuthenticatorVersion = @read`). Otherwise, the service reads the state again and starts over. So two sign-ins with the same
   code at the same moment cannot both succeed, and no wrong code is lost.
4. **Guessing**: After 5 wrong codes in a row, codes are not checked for 15 minutes. That allows 480 guesses a day, and each
   one hits one of the three valid codes with a chance of 3 in 1,000,000, so guessing would take about two years on average.
5. **Storage**: The secret is encrypted with AES-256-GCM. The key is derived from `Unsubscribe:SigningKey` with HKDF, so it is a
   different key than the one for codes and links. The user ID is authenticated as well, so a secret does not work in another
   account. The 10 recovery codes have 80 random bits each and are stored as SHA-256 hashes with the user ID.
6. **QR code**: The browser draws it from the `otpauth://` address with `Net.Codecrete.QrCodeGenerator` (MIT, no other
   packages). The secret never leaves the connection between the API and the browser.

## Alternatives
- **ASP.NET Core Identity**: It has TOTP, but Hermes does not use Identity. Adopting it would change the users, the passwords,
  and the tokens. By default, Identity also stores the secret without encryption.
- **Codes by mail or SMS**: Mails are protected by the same password as many accounts, and SMS can be redirected. Both need
  sending, which can fail or be delayed.
- **Passkeys (WebAuthn)**: Stronger, because they cannot be phished. But they need a JavaScript API in the browser and a
  separate flow for each device, which is a larger change. They can be added later next to TOTP.
- **A separate key for the secrets**: This would be cleaner, but existing setups would then need a new required secret and
  would not start without it. Because recovery codes do not depend on any key, a new `Unsubscribe:SigningKey` does not lock
  anyone out: users sign in with a recovery code and set up the app again.

## Consequences
- **Positive**:
  - A leaked password is not enough to sign in, for users who turn it on.
  - The API stays stateless between the password and the code, and works with any number of instances.
- **Negative**:
  - Whoever loses the phone and all recovery codes cannot sign in any more. There is no support process for this yet.
  - A new `Unsubscribe:SigningKey` makes the codes of all apps invalid until the users set them up again.
  - TOTP codes can be phished in real time, like passwords. Passkeys would prevent this.

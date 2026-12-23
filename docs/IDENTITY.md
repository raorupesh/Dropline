# Sprint 2 · Customer identity

[Documentation](README.md) · Local, synthetic data only

## Decisions before implementation

- [Account persistence](decisions/ADR-007-identity.md)
- [Browser sessions](decisions/ADR-008-browser-cookies.md)
- [Separate customer identity](decisions/ADR-009-customer-boundary.md)
- [Session lifetime and revocation](decisions/ADR-010-session-revocation.md)
- [Owner-scoped reads](decisions/ADR-011-ownership.md)
- [Minimal audit records](decisions/ADR-012-audit.md)

## Identity verification plan

| Check | Expected outcome |
|---|---|
| AUTH-01 | Registration creates a linked identity and customer |
| AUTH-02 | Repeated registration creates no extra account |
| AUTH-03 | Profile failure rolls back identity creation |
| AUTH-04 | Sign-in issues a secure cookie |
| AUTH-05 | Incorrect credentials give a generic response |
| AUTH-06 | Repeated failures cause temporary lockout and request limiting |
| AUTH-07 | Both idle and absolute expiry invalidate access |
| AUTH-08 | Logout prevents cookie reuse |
| AUTH-09 | Browser writes require antiforgery validation |
| AUTH-10 | Customer access is scoped to their own reservations |
| AUTH-11 | Disabled customers lose access |
| AUTH-12 | Only the owner can revoke a session |
| AUTH-13 | Sensitive markers stay out of logs and audit |
| AUTH-14 | Concurrent registration yields a single account |
| AUTH-15 | Database failure denies access |

The browser uses HTTPS on the same origin. No external email service, cloud provider or paid account is required. No inventory-changing endpoint is in scope.

## Browser contract

Send JSON over HTTPS. Include cookies on every request. Before any POST or DELETE, fetch `GET /api/v1/auth/csrf` and copy its `token` field to the `X-CSRF-TOKEN` header. Refresh it after login or logout because the token is bound to the current principal. Never store the authentication cookie or a recovery token in browser storage.

| Method and path under /api/v1 | Body or parameters | Successful response |
|---|---|---|
| GET auth/csrf | None | 200 with a request token and antiforgery cookie |
| POST auth/register | email, displayName, password | 202 for accepted or duplicate registration. Sign in separately |
| POST auth/login | email, password | 204 and an encrypted host-only authentication cookie |
| POST auth/logout | Empty JSON object | 204 and the current session revoked |
| GET me | None | 200 with customerId and displayName |
| GET me/reservations | None | 200 with owned reservations |
| GET me/reservations/{id} | Reservation UUID | 200 with one owned reservation |
| GET me/sessions | None | 200 with active session IDs, issue time, last activity and current flag |
| DELETE me/sessions/{id} | Session UUID | 204, including cookie deletion if current |
| POST auth/forgot-password | email | 202 without disclosing account existence or returning a token |
| POST auth/reset-password | email, token, newPassword | 204 and existing sessions revoked |

HTTP 400 covers insecure transport on mapped API routes, malformed requests and failed antiforgery checks. A missing or expired session gives 401 on protected routes. Missing and foreign resources give 404. A throttled IP receives 429. Database access failures return 503 without database details. No browser endpoint accepts a customer ID to select the owner.

## Local policy and trade-offs

- Passwords are 15–256 characters. ASP.NET Core Identity handles password hashing and checking. Email is the login name. Email ownership verification, passkeys and MFA are deferred.
- Five consecutive failures lock an account for 15 minutes. Login permits 10 requests per minute per IP. Registration permits five per hour. Recovery requests and resets share a three-per-hour IP bucket. A separate account bucket caps recovery delivery at three per hour. These limits live in one process and reset on restart.
- The `__Host-dropline.auth` cookie uses Secure, HttpOnly, SameSite=Lax and path /. PostgreSQL checks the session, customer status and security stamp and updates activity on each authenticated API request. This costs a database write. A request already authorized may finish while another request revokes its session.
- Recovery delivery is disabled by default. On a trusted development machine with synthetic accounts only, Development plus `LocalRecoveryPickup=true` enables a local pickup file named by user UUID under the current user's application data directory in Dropline/Recovery. Protect and remove these files after use. Their contents are credentials. The token expires in 15 minutes and a successful reset invalidates previous tokens. There is no public token retrieval route.
- The local API database principal is trusted to supply the validated customer ID to the read function. Database grants limit returned fields and prevent direct reservation table reads. A compromised API principal can still impersonate customers at that boundary. Independent per-user database enforcement and production access review remain open.

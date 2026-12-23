# ADR-008 · Browser sessions

[Architecture](../ARCHITECTURE.md) · Sprint 2 · Accepted for local implementation

## Decision

Use an encrypted, authenticated host-only cookie with Secure, HttpOnly, SameSite=Lax and path /. Require HTTPS and antiforgery validation for every write, including registration, sign-in and logout. Refresh the request token after changing identity. Keep the client same-origin.

## Verification

AUTH-04, AUTH-09 in the [identity verification plan](../IDENTITY.md).

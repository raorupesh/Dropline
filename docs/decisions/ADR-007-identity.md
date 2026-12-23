# ADR-007 · Account persistence

[Architecture](../ARCHITECTURE.md) · Sprint 2 · Accepted for local implementation

## Decision

Use ASP.NET Core Identity with PostgreSQL and the user-only EF store. Identity hashes and checks passwords and maintains lockouts. Avoid a bespoke password format or paid identity provider. A unique normalized email index arbitrates concurrent registration.

## Verification

AUTH-01 through AUTH-06 and AUTH-14 in the [identity verification plan](../IDENTITY.md).

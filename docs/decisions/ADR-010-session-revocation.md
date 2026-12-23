# ADR-010 · Session lifetime and revocation

[Architecture](../ARCHITECTURE.md) · Sprint 2 · Accepted for local implementation

## Decision

Validate an opaque session ID against PostgreSQL on every authenticated call. A sliding 30-minute inactivity limit cannot extend the absolute eight-hour deadline. Reject revoked sessions, disabled customers and changed security stamps. Storage unavailability denies protected access.

## Verification

AUTH-07, AUTH-08, AUTH-11, AUTH-12, AUTH-15 in the [identity verification plan](../IDENTITY.md).

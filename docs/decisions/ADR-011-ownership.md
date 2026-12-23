# ADR-011 · Owner-scoped reads

[Architecture](../ARCHITECTURE.md) · Sprint 2 · Accepted for local implementation

## Decision

Use the validated customer ID for reservation and session queries. A restricted function returns only matching reservations. A foreign ID and a missing ID both return 404. No HTTP operation creates a reservation until admission exists.

## Verification

AUTH-10 and AUTH-12 in the [identity verification plan](../IDENTITY.md).

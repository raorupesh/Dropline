# ADR-009 · Separate customer identity

[Architecture](../ARCHITECTURE.md) · Sprint 2 · Accepted for local implementation

## Decision

Create one customer profile per identity in one transaction. Resolve the commerce ID on the server. Preserve historical synthetic reservations without inventing owners or silently claiming rows by email.

## Verification

AUTH-01, AUTH-03, AUTH-14 in the [identity verification plan](../IDENTITY.md).

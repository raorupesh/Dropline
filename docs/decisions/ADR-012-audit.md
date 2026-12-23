# ADR-012 · Minimal audit records

[Architecture](../ARCHITECTURE.md) · Sprint 2 · Accepted for local implementation

## Decision

Store a timestamp, optional account ID, fixed event code and correlation ID. Grant insert only to the application for audit rows. Keep email, cookies, passwords, recovery tokens and raw request bodies out of these records. Use synthetic data until retention policy D-04 is agreed.

## Verification

AUTH-13 in the [identity verification plan](../IDENTITY.md).

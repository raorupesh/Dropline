# ADR-015 · Admission credentials

[Sprint 3](../FLASH-SALES.md) · Accepted for local implementation

## Decision and trade-off

Issue an opaque ASP.NET Core Data Protection token after authenticated admission. Protect customer, drop, generation, random admission ID and expiry. Compare against live Redis membership and enforce uniqueness of the used admission in PostgreSQL. All replicas must share a protected key ring.

## Verification

QUEUE-04 through QUEUE-08. See the [evidence record](../EVIDENCE.md) for completed runs.

# ADR-019 · Distributed limits

[Sprint 3](../FLASH-SALES.md) · Accepted for local implementation

## Decision and trade-off

Redis counters bound customer traffic and hashed source IP traffic across API replicas. Use short windows and separate stream leases. Throttling returns 429. Reuse the existing process-local limiter for authentication. Permit owners to cancel during a queue outage.

## Verification

T-16 and T-22. See the [evidence record](../EVIDENCE.md) for completed runs.

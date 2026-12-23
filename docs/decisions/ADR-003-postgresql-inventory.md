# ADR-003 · Serialize inventory per drop

[Architecture](../ARCHITECTURE.md) · Sprint 1 · Accepted for local implementation

## Context

Concurrent duplicates and expiry can contend on the same customer claim. The original functions touched rows in opposite orders.

## Decision

Acquire the drop lock before changing any reservation. Expiry may read an immutable drop ID first, then must recheck eligibility after locking. Keep counters and claims in one transaction. Redis is reserved for admission.

## Consequences and security

A busy drop serializes writes. One operation per transaction keeps lock lifetime short. Future checkout must follow the same order after locking any agent and mandate.

## Verification

Race expiry against duplicate creation, check active rows against held totals, test rollback and run the 1,000-buyer scenario.

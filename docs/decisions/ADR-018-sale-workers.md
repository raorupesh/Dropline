# ADR-018 · Background operations

[Sprint 3](../FLASH-SALES.md) · Accepted for local implementation

## Decision and trade-off

Separate database credentials for HTTP and worker processes. Expiry must run independently of Redis. Lock the drop before a state change. Admit only against recent available stock and reconcile counters against rows. Report mismatches without overwriting inventory.

## Verification

RES-04 and RES-10. See the [evidence record](../EVIDENCE.md) for completed runs.

# ADR-017 · Queue updates

[Sprint 3](../FLASH-SALES.md) · Accepted for local implementation

## Decision and trade-off

Use same-origin server-sent events with a polling fallback. Stream position, state and expiry only. Request a credential separately with antiforgery protection. Bound stream lifetime, recheck the owning session and expire connection leases if the client vanishes.

## Verification

UR-15, UR-25 and T-22. See the [evidence record](../EVIDENCE.md) for completed runs.

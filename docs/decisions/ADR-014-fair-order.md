# ADR-014 · Server order

[Sprint 3](../FLASH-SALES.md) · Accepted for local implementation

## Decision and trade-off

Use one atomic Redis Lua operation to assign sequence and insert the customer once. Rejoining preserves rank. Never accept timestamps or priority from a client. Order is the sequence observed at Redis. Admission order is observable, while purchase timing depends on customer action.

## Verification

QUEUE-01 through QUEUE-03. See the [evidence record](../EVIDENCE.md) for completed runs.

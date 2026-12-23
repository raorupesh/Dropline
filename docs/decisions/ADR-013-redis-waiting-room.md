# ADR-013 · Redis waiting room

[Sprint 3](../FLASH-SALES.md) · Accepted for local implementation

## Decision and trade-off

A hot drop can serialize thousands of writers on one database row. Keep queue membership and pending admissions in Redis with per-drop keys and bounded lifetimes. PostgreSQL owns all inventory. Redis cannot safely promise stock.

## Verification

QUEUE-01 and RES-08. See the [evidence record](../EVIDENCE.md) for completed runs.

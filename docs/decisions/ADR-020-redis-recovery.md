# ADR-020 · Lost queue state

[Sprint 3](../FLASH-SALES.md) · Accepted for local implementation

## Decision and trade-off

Resolve D-05 for local demonstration by requiring a fresh join after complete Redis data loss. The worker checks PostgreSQL availability before initializing a new random generation. Pause new allocation if Redis cannot validate the credential. In-flight validated transactions can finish. An old admission cannot start again after state loss. Position is not recoverable without a durable journal.

## Verification

RES-08 and RES-10. See the [evidence record](../EVIDENCE.md) for completed runs.

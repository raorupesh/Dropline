# ADR-016 · Durable retries

[Sprint 3](../FLASH-SALES.md) · Accepted for local implementation

## Decision and trade-off

Store each completed reservation decision under customer and request UUID. The canonical request is the target drop and admission token. Store its digest, never the token. Replay before contacting Redis after a lost response. Reject changed input with 422. Hold, decision and event commit together. Redis cleanup follows commit and may lag.

## Verification

RES-02, RES-03 and RES-09. See the [evidence record](../EVIDENCE.md) for completed runs.

# ADR-002 · Use-case boundaries

[Architecture](../ARCHITECTURE.md) · Sprint 1 · Accepted for local implementation

## Context

The domain and SQL harness were independent. We need a .NET entry point without coupling domain rules to a provider.

## Decision

The application layer defines reservation use cases and small persistence contracts. Infrastructure implements them. The host composes them. Avoid a generic repository and framework-specific domain types.

## Consequences and security

Separate reserve and expire capabilities prevent accidental worker registration in the API. Database grants remain the enforcement boundary.

## Verification

Use fake stores for input validation, then exercise real PostgreSQL through the same contracts.

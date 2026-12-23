# ADR-005 · Restricted database capabilities

[Architecture](../ARCHITECTURE.md) · Sprint 1 · Accepted for local implementation

## Context

A privileged test connection could mask missing grants. The host must never receive migration credentials.

## Decision

Provision separate migration, API and worker roles in a disposable cluster. Own functions with a non-superuser role. Use schema-qualified objects with a fixed search path, revoke public execution and grant only the required operations.

## Consequences and security

Function owners carry elevated table permissions. Restrict schema creation and review every function change. API cannot update counters or expire holds. Defer read-only diagnostics until needed.

## Verification

Run as separate login roles. Check allowed calls, denied table writes, cross-role execution and public access. See [PostgreSQL function security](https://www.postgresql.org/docs/18/sql-createfunction.html#SQL-CREATEFUNCTION-SECURITY).

# ADR-004 · EF Core migration history and SQL operations

[Architecture](../ARCHITECTURE.md) · Sprint 1 · Accepted for local implementation

## Context

The original SQL fixture defines a fresh schema. Installing it independently of EF could leave incompatible databases.

## Decision

Use EF Core migrations as the .NET installation path. Embed versioned SQL for PostgreSQL functions and use parameterized calls through Npgsql. Preserve the original SQL for baseline replay.

## Consequences and security

A legacy untracked database needs an explicit upgrade decision. Never stamp a migration as applied based only on table names. Start with a fresh disposable database. No automatic destructive downgrade.

## Verification

Migrate an empty database, reapply, inspect pending migrations and verify transaction rollback.

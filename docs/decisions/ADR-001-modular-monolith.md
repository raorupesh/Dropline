# ADR-001 · One commerce application

[Architecture](../ARCHITECTURE.md) · Sprint 1 · Accepted for local implementation

## Context

Reservation, payment and delegated spend will share a consistency boundary.

## Decision

Keep one transactional commerce application. Split operational processes for migration and background work. Separate services per entity would introduce cross-service coordination before any measured need.

## Consequences and security

A single deployment couples changes. Keep migrations and privileged jobs out of request handling.

## Verification

Build the solution, verify independent startup checks and run the same reservation operation from integration tests.

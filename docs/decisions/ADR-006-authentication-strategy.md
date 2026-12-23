# ADR-006 · No unauthenticated reservation route

[Architecture](../ARCHITECTURE.md) · Sprint 1 · Boundary accepted, identity implementation deferred

## Context

A caller-provided customer UUID cannot prove identity. Authentication and queue admission are separate milestones.

## Decision

Expose only liveness and readiness in Sprint 1. Keep reserve and expiry internal. Later resolve customer identity from an authenticated browser session or an agent binding and enforce admission before calling the application.

## Consequences and security

A health endpoint must reveal no connection details. A missing or unusable database fails readiness. The service is not ready for public commerce.

## Verification

Verify liveness, failed and successful readiness and absence of reservation routes. Require API-01 before opening any business endpoint.

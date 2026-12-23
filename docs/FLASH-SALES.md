# Sprint 3 · Flash sales

[Documentation](README.md) · [Workflow diagrams](FLASH-DIAGRAMS.md)

## Shopper workflow

Use HTTPS and the [session and antiforgery contract](IDENTITY.md). Send the session cookie on protected requests and X-CSRF-TOKEN on every write. The public catalog is read-only. Paths below use /api/v1.

| Method and path | Behavior |
|---|---|
| GET /drops and /drops/{id} | Public product, price in cents, currency, availability and sale window. Allocated units can return on release |
| POST /drops/{id}/queue/join | Join up to five minutes before opening. Rejoining while waiting preserves position |
| GET /drops/{id}/queue | Read the current customer's state and position |
| GET /drops/{id}/queue/stream | Server-sent events for up to 30 seconds. Reconnect or poll after disconnect. Two concurrent streams per customer |
| POST /drops/{id}/admission | Exchange admitted status for an admissionToken and expiresAt. Keep the token in memory |
| POST /drops/{id}/reservations | Send a fresh nonzero UUID in Idempotency-Key and only `{"admissionToken":"<token>"}` in JSON. A successful hold returns 201 |
| GET /me/reservations/{id} | Read current state as owner |
| DELETE /me/reservations/{id} | Release a cancellable hold. Repeated cancellation returns 204. Foreign or missing holds return 404 |

After a lost response retry with the **same key, drop and exact token**. A stored result is the original decision, even after cancellation. Fetch current state separately. Changing the drop or token under a recorded key returns 422. Invalid admission returns 403. A sale or inventory conflict returns 409. A recovering queue returns 503. After complete Redis loss the worker creates a fresh generation and shoppers must rejoin. Existing holds, recorded retries and cancellation remain available through PostgreSQL.

## Operational limits

Redis uses 60-second windows. Each customer gets five joins, 30 status checks, 30 stream starts, 30 admission requests, ten distinct reservation keys and ten cancellation attempts per window. Source IP limits are twenty times those counts. Throttling returns 429. Recorded retries bypass Redis, so protect database reads and the public catalog at ingress before deployment. During Redis outages cancellation retains the local IP limit.

An admission lasts at most two minutes. It grants permission to compete for a hold. The worker admits at most 50 per batch subject to available stock and live grants. Only the database transaction allocates a unit. The queue and database have separate clocks and transactions. Keep clocks synchronized and monitor drift. A crash after commit can temporarily reduce admission capacity until the grant expires.

## Decisions

- [ADR-013 · Redis waiting room](decisions/ADR-013-redis-waiting-room.md)
- [ADR-014 · Server order](decisions/ADR-014-fair-order.md)
- [ADR-015 · Admission credentials](decisions/ADR-015-admission.md)
- [ADR-016 · Durable retries](decisions/ADR-016-reservation-retries.md)
- [ADR-017 · Queue updates](decisions/ADR-017-queue-streams.md)
- [ADR-018 · Background operations](decisions/ADR-018-sale-workers.md)
- [ADR-019 · Distributed limits](decisions/ADR-019-queue-limits.md)
- [ADR-020 · Lost queue state](decisions/ADR-020-redis-recovery.md)

## Security review before implementation

| Threat | Required control |
|---|---|
| T-11 Queue bypass | Deny reserve without a live admission and remove runtime access to the original unguarded function |
| T-12 Duplicate tabs | Use the authenticated customer UUID as the unique queue member |
| T-13 Replay | Unique admission ID and durable replay for the original customer and request |
| T-14 Sharing | Verify the protected customer, drop, generation and deadline |
| T-15 Hoarding | One active claim per customer and drop. Free unused admissions on expiry |
| T-16 Flooding | Bound customer and IP requests, admissions per second and simultaneous streams |
| T-17 Price or quantity manipulation | Read price and window under a database lock. Accept only one unit |
| T-18 Foreign cancellation | Recheck owner and state before release. Return the same 404 as for a missing claim |
| T-19 Oversell | Preserve inventory constraints, transactional events and conditional releases |
| T-20 Lost queue | Stop new admissions until state can be reconstructed. Require rejoin after full loss |
| T-21 Secret exposure | Never return admission credentials in SSE, URLs, request logs or audit events |
| T-22 Revoked session | Revalidate stream ownership periodically and close when invalid |

Redis and the API are trusted for admission. Only PostgreSQL grants stock. Network isolation, protected keys and access controls remain mandatory before any shared deployment. No agent channel or payment is introduced in this sprint.

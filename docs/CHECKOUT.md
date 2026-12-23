# Sprints 4 and 5 · Checkout and fulfillment

[Documentation](README.md) · [Previous step](FLASH-SALES.md)

## ADR-021 · Durable checkout (UR-05 and UR-06)

POST /api/v1/checkout accepts only reservationId and paymentMethod, a nonzero UUID Idempotency-Key header, an authenticated cookie and X-CSRF-TOKEN. Use only the synthetic values demo_success and demo_decline. Never submit card details. PostgreSQL locks the customer, drop and reservation, verifies ownership and the deadline and moves held to paying before returning 202. A retry returns the same operation ID. Changing the reservation or method under a recorded key returns 422. Another key cannot start another payment for that hold.

GET /api/v1/me/orders/{id} returns the current processing, paid or declined status and fulfillment flag. Amount and currency come from the original hold. Missing and foreign records return 404. Expiry and cancellation cannot release a paying hold.

## ADR-022 · Local payment recovery

A worker records the simulated provider decision separately from settlement. A unique reference per order makes retries safe. A crash between commits leaves the order processing and stock held. The next pass reads the existing decision. A decline releases stock. Capture moves held to sold and writes a paid event in the same transaction. No network provider, authorization lifecycle or real money is involved.

```mermaid
sequenceDiagram
    participant C as Shopper
    participant A as API
    participant D as PostgreSQL
    participant W as Worker
    C->>A: Checkout with request key
    A->>D: Lock and validate owner, hold and deadline
    D-->>C: 202 with order ID via API
    W->>D: Persist simulated payment decision
    Note over W,D: Restart can resume here
    W->>D: Settle inventory and enqueue if paid
    C->>A: Read own order
    A-->>C: Status and fulfillment flag
```

## ADR-023 · Local delivery (UR-07)

Use a PostgreSQL outbox and durable local delivery table to exercise the broker boundary without a Kafka installation. The relay may deliver a paid event again. An inbox keyed by event ID and a unique fulfillment per paid order prevent duplicate work. Keep inbox, fulfillment and acknowledgment atomic. External shipping, broker partitions and broker failover remain outside this simulation.

```mermaid
flowchart LR
    A[Paying] --> B{Recorded decision}
    B -->|Declined| C[Release unit]
    B -->|Captured| D[Paid order and outbox]
    D --> E[Local delivery queue]
    E --> F{New inbox ID?}
    F -->|Yes| G[Record fulfillment]
    F -->|No| H[Acknowledge duplicate]
    G --> I[Order status]
```

### Upgrade from Sprint 4

[Migration 005](../src/Dropline.Infrastructure/Sql/005_checkout.sql) stays unchanged. [Migration 006](../src/Dropline.Infrastructure/Sql/006_fulfillment.sql) adds the fulfillment timestamp, updates the owner-only order response and creates delivery tables. Under the migration transaction's order table lock, it installs a trigger for processing-to-paid transitions and inserts one event for each previously paid order. Declines are excluded. A pending order enters the outbox only when it becomes paid. Event insertion failure rolls back settlement.

The backfill assumes Sprint 4 orders have never shipped. This demo records local fulfillment only. Reconcile any external shipment history before adapting the backfill to live orders. Expect writes to wait while the migration holds the lock.

## Trust boundaries

The API may start and read customer operations through restricted functions. The worker may advance persisted operations, with no caller-supplied amount or capture outcome. The database owner controls migrations. The simulator shares the database failure domain. Before external use, isolate provider credentials, reconcile provider references independently, limit request volume and establish retention and escalation policies for unresolved payments.

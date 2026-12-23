# Sprint 4 · Checkout and payment recovery

[Documentation](README.md) · [Previous step](FLASH-SALES.md)

## ADR-021 · Durable checkout (UR-05 and UR-06)

POST /api/v1/checkout accepts only reservationId and paymentMethod, a nonzero UUID Idempotency-Key header, an authenticated cookie and X-CSRF-TOKEN. Use only the synthetic values demo_success and demo_decline. Never submit card details. PostgreSQL locks the customer, drop and reservation, verifies ownership and the deadline and moves held to paying before returning 202. A retry returns the same operation ID. Changing the reservation or method under a recorded key returns 422. Another key cannot start another payment for that hold.

GET /api/v1/me/orders/{id} returns the current processing, paid or declined status. Amount and currency come from the original hold. Missing and foreign records return 404. Expiry and cancellation cannot release a paying hold.

## ADR-022 · Local payment recovery

A worker records the simulated provider decision separately from settlement. A unique reference per order makes retries safe. A crash between commits leaves the order processing and stock held. The next pass reads the existing decision. A decline releases stock. Capture moves held to sold and marks the order paid in the same transaction. No network provider, authorization lifecycle or real money is involved.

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
    W->>D: Settle inventory and order status
    C->>A: Read own order
    A-->>C: Payment status
```

## Trust boundaries

The API may start and read customer operations through restricted functions. The worker may advance persisted operations, with no caller-supplied amount or capture outcome. The database owner controls migrations. The simulator shares the database failure domain. Before external use, isolate provider credentials, reconcile provider references independently, limit request volume and establish retention and escalation policies for unresolved payments.

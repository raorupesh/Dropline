# Flash-sale architecture and workflows

[Sprint 3](FLASH-SALES.md) · Local design. Payment transitions belong to a future release.

## System boundaries

```mermaid
flowchart TB
  Browser --> HTTPS[HTTPS API]
  HTTPS --> Auth[Identity and session]
  Auth --> Limits[Admission and rate limits]
  Limits --> Redis[(Redis queue)]
  Limits --> Reserve[Reservation service]
  HTTPS --> Catalog[Public catalog]
  Catalog --> PG[(PostgreSQL)]
  Reserve --> PG
  Redis --> SSE[Queue state only]
  SSE --> Browser
  Worker[Separate worker login] --> Redis
  Worker --> PG
  PG --> Audit[Reservation events]
```

## Capacity control

```mermaid
flowchart LR
  Requests[10000 buyers] --> Queue[Sorted queue]
  Queue --> Gate[Available units minus outstanding admissions]
  Gate --> Batch[Up to 50 each second]
  Batch --> Lock[Lock drop in PostgreSQL]
  Lock --> Inventory[At most 500 units for a 500 unit drop]
```

These are example scale targets. See the [test record](EVIDENCE.md) for measured workload sizes.

## One customer across tabs

```mermaid
flowchart LR
  Tab1 --> Owner[Server-resolved customer]
  Tab2 --> Owner
  Tab3 --> Owner
  FutureAgent -.-> Owner
  Owner --> Member[One member per drop]
  Member --> Rank[One position]
```

## Customer sequence

```mermaid
sequenceDiagram
  actor Buyer
  participant API
  participant Redis
  participant Worker
  participant SQL as PostgreSQL
  Buyer->>API: Browse drops
  API->>SQL: Read catalog
  Buyer->>API: Authenticated join with CSRF
  API->>Redis: Allocate or retrieve position
  Redis-->>Buyer: Position via API
  Worker->>SQL: Check sale window and inventory
  Worker->>Redis: Admit oldest eligible members
  API-->>Buyer: SSE admitted notification
  Buyer->>API: Request protected credential
  API->>Redis: Read current admission
  API-->>Buyer: Bound token
  Buyer->>API: Reserve with token and request UUID
  API->>SQL: Look up previous result
  alt Committed retry
    SQL-->>API: Original decision
  else New attempt
    API->>Redis: Check admission
    API->>SQL: Lock and commit claim, decision and event
    API->>Redis: Remove matching admission
  end
  API-->>Buyer: Result
```

## Lifecycle

```mermaid
stateDiagram-v2
  [*] --> Waiting
  Waiting --> Admitted
  Admitted --> Waiting: Rejoin after timeout
  Admitted --> Held: Reservation committed
  Held --> Released: Expired or cancelled
  Released --> Waiting: Rejoin during open sale
  Held --> Paying: Future checkout
  Paying --> Paid: Future capture
  Paying --> Released: Future confirmed failure
  Paid --> [*]
```

## Relational model

```mermaid
erDiagram
  PRODUCTS ||--o{ DROPS : offers
  DROPS ||--o{ RESERVATIONS : allocates
  CUSTOMERS o|..o{ RESERVATIONS : owns
  CUSTOMERS ||--o{ RESERVATION_REQUESTS : submits
  RESERVATION_REQUESTS o|--o| RESERVATIONS : produces
  RESERVATIONS ||--o{ RESERVATION_EVENTS : records
  PRODUCTS {
    text sku PK
    text name
    text category
  }
  DROPS {
    uuid id PK
    text sku FK
    integer total
    integer held
    integer sold
  }
  RESERVATION_REQUESTS {
    uuid customer_id PK
    uuid request_id PK
    uuid admission_id UK
    text digest
    text outcome
  }
  RESERVATIONS {
    uuid id PK
    uuid drop_id FK
    uuid customer_id
    timestamptz expires_at
  }
```

## Failure and recovery

```mermaid
flowchart TD
  Request --> Prior{Committed decision?}
  Prior -->|Yes| Replay[Replay matching result]
  Prior -->|No| Live{Redis reachable?}
  Live -->|No| Pause[503 and retry later]
  Live -->|Yes| Generation{Same live generation?}
  Generation -->|No| Rejoin[Rejoin when worker initializes]
  Generation -->|Yes| Validate[Check owner, deadline and admission]
  Validate --> Tx[Commit once or reject]
  Pause --> Recovery[Read stock and reconcile]
  Recovery --> Rejoin
  Existing[Existing PostgreSQL holds] --> Release[Owner cancellation or worker expiry]
```

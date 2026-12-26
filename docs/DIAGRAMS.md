# System architecture and workflows

[Documentation](README.md) / Diagrams · [Design decisions](ARCHITECTURE.md) · [Security review](SECURITY.md)

See the [agent registration and revocation sequence](AGENT-IDENTITY.md) and [delegated approval workflow](MANDATES.md).

See the [checkout sequence and fulfillment workflow](CHECKOUT.md) for Sprints 4 and 5.

Start with the [Sprint 3 architecture, capacity, multi-tab, sequence, lifecycle, data and recovery diagrams](FLASH-DIAGRAMS.md).

The first two diagrams show Sprint 2. Figures 1–3 document the Sprint 1 baseline. Figures 4–6 describe the proposed service.

## Customer identity and data

```mermaid
erDiagram
  USERS ||--|| CUSTOMERS : "linked at registration"
  USERS ||--o{ SESSIONS : owns
  USERS o|--o{ SECURITY_EVENTS : "optional actor"
  CUSTOMERS o|..o{ RESERVATIONS : "logical owner"
  USERS {
    uuid Id PK
    string NormalizedEmail UK
    string PasswordHash
    string SecurityStamp
  }
  CUSTOMERS {
    uuid id PK
    uuid user_id FK
    boolean active
  }
  SESSIONS {
    uuid id PK
    uuid user_id FK
    timestamp issued_at
    timestamp last_seen
    timestamp revoked_at
  }
```

The audit actor and reservation owner are logical associations. An unknown login has no actor ID. Historical synthetic claims can lack a linked customer.

## Browser workflow

```mermaid
sequenceDiagram
  actor Browser
  participant API as HTTPS API
  participant Identity as ASP.NET Core Identity
  participant DB as PostgreSQL
  Browser->>API: Obtain CSRF token and cookie
  Browser->>API: Register with token
  API->>Identity: Validate and create account
  Identity->>DB: Insert user in transaction
  API->>DB: Insert profile and audit, then commit
  API-->>Browser: Accepted
  Browser->>API: Login with token
  API->>Identity: Verify password and lockout
  API->>DB: Check active profile and create session
  API-->>Browser: Secure session cookie
  Browser->>API: Request private reservation
  API->>DB: Validate session, deadlines and owner
  alt Valid session
    API->>DB: Read by customer and reservation ID
    API-->>Browser: Owned row or 404
  else Revoked or expired
    API-->>Browser: 401
  end
  Browser->>API: Refresh CSRF token then logout
  API->>DB: Revoke current session and record event
  API-->>Browser: Clear cookie
```

Registration rolls back if either insert fails. Repeated registration returns the same accepted status. If a protected request cannot validate its session against the database it fails closed.

## 1. Sprint 1 execution paths

```mermaid
flowchart TB
  subgraph Domain["Domain checks"]
    Checks[Domain checks] --> Rules[Reservation state and clock rules]
  end
  subgraph Integration[".NET integration suite"]
    Test[xUnit] --> Setup[Roles and EF Core migrations]
    Test --> App[ReserveItem and ExpireHold]
    App --> Stores[Npgsql role-specific connections]
    Test --> Host[In-process HTTP health checks]
  end
  subgraph DB["Local PostgreSQL 18"]
    Functions[reserve_one and expire_one] --> Rows[(drops and reservations)]
  end
  Stores --> Functions
  Setup --> DB
  Host -->|Readiness only| DB
  Race[Node SQL baseline] --> Baseline[(Separate PostgreSQL with migration 001)]
```

The embedded launcher supplies an isolated PostgreSQL instance to xUnit. Testcontainers is an alternative fixture backend. The baseline runner creates its own instance. The API exposes health status only. Neither test path invokes a payment provider.

## 2. Reservation data model

```mermaid
erDiagram
  DROPS ||--o{ RESERVATIONS : records
  DROPS {
    uuid id PK
    text sku
    timestamptz opens_at
    timestamptz closes_at
    bigint price_cents
    text currency
    integer total
    integer held
    integer sold
  }
  RESERVATIONS {
    uuid id PK
    uuid drop_id FK
    uuid customer_id
    integer quantity
    bigint price_cents
    text currency
    timestamptz expires_at
    text state
  }
```

Every reservation belongs to one drop. A customer UUID currently has no customer-table foreign key. The partial unique index permits one non-released reservation per customer and drop. Price and currency are copied at reservation time. The inventory constraint limits held plus sold to total. Agreement between counters and rows also depends on the write path.

## 3. Current hold creation and release

```mermaid
sequenceDiagram
  participant R as Application via Npgsql
  participant F as SQL functions
  participant D as Drop row
  participant H as Reservation rows
  R->>F: reserve_one(drop, customer)
  F->>D: Lock row and check time and capacity
  alt Missing, closed or full
    F-->>R: Null
  else Eligible
    F->>H: Insert one unit with price and expiry
    alt Existing active claim
      F-->>R: Null without increment
    else Inserted
      F->>D: Increment held in same transaction
      F-->>R: Reservation UUID
    end
  end
  opt Later expiry call
    R->>F: expire_one(id)
    F->>H: Read immutable drop ID
    F->>D: Lock drop if reservation exists
    F->>H: Recheck held state and deadline before release
    alt Row changed
      F->>D: Decrement held in same transaction
      F-->>R: True
    else Early, missing or already transitioned
      F-->>R: False
    end
  end
```

The fixture explicitly calls expiry. There is no scheduled worker. A null result is intentionally shown without a user-facing reason because the function does not distinguish those outcomes.

## 4. Target service boundaries

```mermaid
flowchart TB
  subgraph Outside["Untrusted inputs"]
    Browser[React storefront]
    Agent[Shopping agent and model]
  end
  subgraph Service["Dropline service boundary"]
    REST[REST and browser session]
    MCP[MCP and agent identity]
    App[Shared application rules]
    Jobs[Expiry and recovery workers]
    Relay[Outbox relay]
  end
  Browser --> REST
  Agent --> MCP
  REST --> App
  MCP --> App
  App --> Queue[(Redis admission)]
  App --> Store[(PostgreSQL)]
  App --> Mock[Payment mock]
  Jobs --> Store
  Jobs --> Mock
  Store --> Relay
  Relay --> Kafka[Kafka paid events]
  Kafka --> Worker[Fulfillment worker]
  Worker --> Store
  App -.-> Trace[Redacted telemetry]
  Jobs -.-> Trace
```

The shared application verifies identity, ownership, admission and spending limits. Redis manages queue order. PostgreSQL holds the durable allocation, order, ledger and outbox. The mock provider owns the outcome of its calls. Dashed arrows show diagnostic data. No cloud environment is required by this design.

## 5. Target shopper checkout and recovery

```mermaid
flowchart TD
  Join[Join shared queue] --> Admit{Valid admission?}
  Admit -->|No| Wait[Wait or reconnect]
  Wait --> Admit
  Admit -->|Yes| Hold{Hold granted?}
  Hold -->|No| Stop[Report unavailable or existing claim]
  Hold -->|Yes| Start{Eligible at payment start?}
  Start -->|Expired| Release[Release allocations once]
  Start -->|Yes| Intent[Commit intent and idempotency record]
  Intent --> Provider[Authorize then capture with stable references]
  Provider --> Result{Provider outcome}
  Result -->|Unknown| Pending[Show processing and keep allocations]
  Pending --> Lookup[Recover by provider reference]
  Lookup --> Result
  Result -->|Declined or confirmed void| Release
  Result -->|Capture failed after authorization| Void[Request void and verify outcome]
  Void --> Lookup
  Result -->|Captured| Paid[Commit paid order, counters and outbox]
  Paid --> Send[Relay paid event]
  Send --> Fulfill[Deduplicate and record fulfillment]
```

A retry returns the stored operation or result. An ambiguous provider outcome remains pending until reconciled or escalated. Recovery reuses the original reference. An outage after capture must never trigger a second purchase. The escalation deadline is open under D-03.

## 6. Target agent authorization and human approval

```mermaid
flowchart TD
  Auth[Resolve active agent and owner] --> Scope{Valid mandate and item?}
  Scope -->|No| Deny[Reject and audit]
  Scope -->|Yes| Queue[Use owner queue and reserve one item]
  Queue --> Held{Eligible hold?}
  Held -->|No| Deny
  Held -->|Yes| Budget{Within hard cap?}
  Budget -->|No| Deny
  Budget -->|Yes| Reserve[Reserve budget atomically]
  Reserve --> Threshold{Cumulative threshold reached?}
  Threshold -->|Yes| Decision{Owner decision}
  Decision -->|Denied or expired| Undo[Release stock and budget once]
  Decision -->|Approved for exact purchase| Check
  Threshold -->|No| Check[Recheck authority and deadlines under lock]
  Check --> Valid{Still eligible?}
  Valid -->|No| Undo
  Valid -->|Yes| Commit[Commit payment initiation]
  Commit --> Pay[Continue provider flow in figure 5]
```

An approval can never raise the hard cap. A hard-cap rejection creates no budget allocation. An existing unconsumed hold remains subject to expiry. Revocation before initiation prevents payment. Once initiation commits, reconciliation must finish. The absolute approval deadline remains open under D-02 in the [BRD](BRD.md).

## Sprint 8 local agent

See [MCP transport, credential boundaries and checkout sequence](MCP.md) for ADR-029 through ADR-031.

## Sprint 9 local AI architecture

```mermaid
flowchart LR
    Editor[VS Code] -->|stdio| Read[Read-only MCP process]
    Ask[Console preview] -->|Prompt only| Model[Loopback Ollama]
    Model -->|Candidate query| Check[Validate literal term]
    Check -->|Accepted| Read
    Check -->|Rejected| Stop[Stop preview]
    Read -->|Authenticated reads| API[Local HTTPS API]
    Buy[Explicit console purchase] --> Write[Purchase MCP process]
    Write -->|Delegated steps| API
    API --> Redis[Shared queue]
    API --> DB[PostgreSQL mandates and orders]
```

## Sprint 9 preview and permission checks

```mermaid
sequenceDiagram
    participant C as Preview client
    participant O as Ollama
    participant M as Read-only MCP
    participant A as Dropline API
    C->>O: Extract product text
    O-->>C: Structured query
    alt Invalid or invented query
        C-->>C: Stop before tool calls
    else Literal query
        C->>M: Read permission and search catalog
        M->>A: Check credentials and fetch data
        A-->>M: Scope, balance and products
        M-->>C: Structured results
        C->>C: Apply scope and price ceiling
        opt Matching release
            C->>M: Check availability
            M->>A: Read drop status
            A-->>M: Stock estimate
            M-->>C: Return status for preview
        end
    end
    Note over M,A: Any write on this server stops before the API
```

## Sprint 10 independent checks

```mermaid
flowchart LR
    Inputs[35 synthetic requests] --> Adapter[Production query extractor]
    Adapter --> Ollama[Local Qwen model]
    Ollama --> Validate[Validate literal term]
    Validate --> Score[Compare to expected label]
    Score --> File[Timestamped JSON report]
    Tests[16 security cases] --> API[Local API test host]
    API --> Queue[Disposable Redis]
    API --> DB[Disposable PostgreSQL]
    API --> Logs[Captured application logs]
    DB --> Verify[Check orders and outcomes]
    Logs --> Verify
    Queue --> Verify
```

The model evaluation process has no commerce client. The security suite tests requests directly so a model choosing a harmless answer cannot mask a missing authorization check.

## Sprint 10 cumulative approval example

```mermaid
sequenceDiagram
    participant Agent
    participant API
    participant DB as Mandate ledger
    participant Owner
    Agent->>API: First admitted purchase, 5000 cents
    API->>DB: Lock mandate, check 15000 cap and 8000 threshold
    DB-->>API: Start simulated payment
    Agent->>API: Second admitted purchase, 5000 cents
    API->>DB: Include first purchase in current usage
    DB-->>API: Record pending review for cumulative 10000
    API-->>Agent: 202 pending
    Owner->>API: Read pending decision
    Note over API,DB: Only one order exists before review
```

## Sprint 11 workload boundaries

```mermaid
flowchart LR
    K[k6 OSS] -->|2400 reads in 60 seconds| API[Loopback HTTPS API]
    K -->|50 retries of one checkout| API
    N[Node shopper clients] -->|Cookies and CSRF| API
    C[3 console agents] -->|stdio| M[3 MCP servers]
    M -->|Signed permissions| API
    API --> Q[Redis queue]
    API --> DB[(Disposable PostgreSQL)]
    W[Worker] --> Q
    W --> DB
    DB --> V[Check orders, captures, fulfillment and stock]
    V --> J[Aggregate JSON results]
    K --> J
```

The [measurements](LOADTEST.md) distinguish catalog reads, retries and complete purchases. Arrows summarize separate scenarios.

## Sprint 11 controlled queue order

```mermaid
flowchart TB
    Q[10 entrants, agents at ranks 2, 5 and 9]
    Q --> A[Admit ranks 1 to 5]
    Q --> B[Keep ranks 6 to 10 waiting]
    A --> H[3 shopper purchases]
    A --> G[2 delegated purchases]
    B --> R[5 remaining positions, including agent 9]
    H --> F[5 captures and 5 fulfillments]
    G --> F
```

## Sprint 11 recovery after durable checkout

```mermaid
sequenceDiagram
    participant H as Harness
    participant A as API
    participant W as Worker
    participant D as PostgreSQL
    H->>W: Stop after four holds
    H->>A: Submit four checkouts
    A->>D: Persist four processing orders
    H->>A: Stop, wait three seconds and restart
    H->>D: Lock local delivery table
    H->>W: Restart worker
    W->>D: Settle two successes and two declines
    D-->>H: Two outbox entries awaiting handoff
    H->>D: Release delivery lock
    W->>D: Deliver and fulfill two orders
    D-->>H: Two captures, two fulfillments, no held units
```

See [resilience drills](RESILIENCE.md) for the separate Redis outage and recovery check.

## Sprint 11 catalog latency across two runs

Milliseconds per HTTPS catalog request, using k6 request duration. The bars compare two separate 60-second ramps on the same development machine.

```mermaid
xychart-beta
    title "Catalog request duration in milliseconds"
    x-axis ["Run 1 median", "Run 2 median", "Run 1 p95", "Run 2 p95", "Run 1 p99", "Run 2 p99"]
    y-axis "Milliseconds" 0 --> 32
    bar [1.97, 2.63, 6.81, 4.52, 29.61, 5.38]
```

## Sprint 12 checkout trace

```mermaid
sequenceDiagram
    participant C as Synthetic shopper
    participant A as API
    participant D as PostgreSQL
    participant W as Worker
    participant T as Loopback OTLP receiver
    C->>A: Queue, reserve and checkout with shared test trace ID
    A->>D: Set transaction-local parent and create order
    A-->>C: Accepted
    A->>T: Export route spans and request duration
    W->>D: Settle next order
    D-->>W: Original checkout parent
    W->>T: payment.settle under checkout
    alt Paid
        W->>D: Consume delivery and record fulfillment
        D-->>W: Return parent and clear stored value
        W->>T: delivery.consume under checkout
    else Declined
        Note over D: Parent cleared during settlement
    end
    W->>T: Processed work counter
```

## Sprint 12 delivery workflow

```mermaid
flowchart TD
    E[Public repository PR, main push or manual run] --> V[Check Compose and Terraform]
    V --> B[Build with warnings as errors]
    B --> I[Domain, unit, integration and race checks]
    I --> O[Trace smoke test and saved benchmark verification]
    O --> P[Publish API and worker locally on runner]
    P --> C[Check package layout]
    C --> M{Main push and artifact uploads enabled?}
    M -->|Yes| R[Retain artifact for one day]
    M -->|No| S[Finish without upload]
```

The [operations guide](OPERATIONS.md) describes the distinction between the Aspire dashboard and the standalone test receiver.

## Sprint 13 · Interrupted checkout

```mermaid
sequenceDiagram
    participant S as Shopper
    participant B as Browser
    participant A as Checkout API
    participant W as Worker
    S->>B: Simulate checkout
    B->>A: Submit hold and request key
    A--xB: Accepted response lost
    B-->>S: Show interruption and remaining time
    S->>B: Retry in same tab
    B->>A: Reuse original key
    A-->>B: Return accepted order
    W->>W: Process durable order
    B->>A: Read order status
    A-->>B: Fulfilled
    B-->>S: Show demo confirmation
```

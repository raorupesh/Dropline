# Dropline architecture and decisions

[Documentation](README.md) / Architecture · [Diagrams](DIAGRAMS.md) · [Verification record](EVIDENCE.md)

## Sprint 7 - Agent identity

[ADRs 025 and 026](AGENT-IDENTITY.md) describe agent identity and owner controls. Migration 007 stores only the credential digest. [ADRs 027 and 028](MANDATES.md) describe migration 008, signed permissions, the spending ledger and owner reviews.

## Sprints 4 and 5 - Local order processing

[ADRs 021-023](CHECKOUT.md) describe checkout, recovery and fulfillment. The worker advances simulated payments and local deliveries independently. Separate provider hosts and Kafka in the target architecture remain future work.

## Sprint 3 - Flash sales

The [API](../src/Dropline.Api/FlashSales.cs) authenticates customers and checks admission. A [Redis script](../src/Dropline.Infrastructure/Queue/waiting.lua) serializes queue changes per drop. The [fourth migration](../src/Dropline.Infrastructure/Sql/004_flash_sales.sql) moves the API role from direct allocation to a transactional reservation function. PostgreSQL enforces the stock ceiling even if the worker reads an outdated capacity.

A [separate worker](../src/Dropline.Worker/Program.cs) checks admission and expiry every second and reports inventory drift every 30 seconds. Expiry runs independently of Redis. API readiness alone cannot establish queue availability. See [ADRs 013-020](FLASH-SALES.md) and [workflows](FLASH-DIAGRAMS.md).

## Sprint 2 · Customer access

The [identity contract and ADRs 007–012](IDENTITY.md) define the browser security boundary. ASP.NET Core Identity uses its EF user store for password, lockout and stamp operations. The minimal user schema supports these fields only. External providers, claims tables and role management require a later migration. Cookie validation resolves an active session and customer before a handler can access the [customer context](../src/Dropline.Application/CustomerContext.cs).

The [account handlers](../src/Dropline.Api/AccountActions.cs) currently coordinate Identity and SQL through the same scoped Accounts context. Registration wraps both writes in one transaction. The [third migration](../src/Dropline.Infrastructure/Sql/003_identity.sql) adds the user, customer, session and audit tables plus an owner-filtered reservation function. Old test reservations have synthetic customer UUIDs, so no foreign key has been added from reservations to customers yet.

The [disposable bootstrap](../tools/Dropline.Local/DisposableDatabase.cs) provisions identity and audit schemas owned by the migrator before applying all ten migrations. For an existing Sprint 1 database a database administrator must provision those schemas first. Do not run the disposable bootstrap against a populated installation. The launcher starts the migration process and the HTTP process separately, with only the restricted connection supplied to the latter.

## Sprint 1 decisions

- [ADR-001 · One commerce application](decisions/ADR-001-modular-monolith.md)
- [ADR-002 · Use-case boundaries](decisions/ADR-002-clean-architecture.md)
- [ADR-003 · Serialize inventory per drop](decisions/ADR-003-postgresql-inventory.md)
- [ADR-004 · EF Core migration history and SQL operations](decisions/ADR-004-ef-core-and-sql.md)
- [ADR-005 · Restricted database capabilities](decisions/ADR-005-database-security.md)
- [ADR-006 · No unauthenticated reservation route](decisions/ADR-006-authentication-strategy.md)

## Sprint 1 implementation

The [application layer](../src/Dropline.Application/Reservations.cs) checks identifiers and cancellation before delegating to [parameterized Npgsql operations](../src/Dropline.Infrastructure/Stores.cs). Each operation is one database statement. PostgreSQL determines the time, quantity and price. The separate in-memory domain object models later payment transitions. Sprint 3 added scheduled expiry.

Sprint 1 registered the reserve capability without an HTTP write route. Sprint 2 adds reservation reads and expands readiness checks to include account and reservation read permissions. The AppHost accepts a supplied connection string and monitors the API.

### Database setup

The [integration fixture](../tests/Dropline.IntegrationTests/DatabaseFixture.cs) is the executable example for a fresh disposable cluster. It creates three non-superuser logins with temporary passwords. The administrator provisions roles and schema grants. Only the migrator may create application objects in the public schema. Remove implicit function execution by PUBLIC before installation.

1. As `dropline_migrator`, apply [EF Core migrations](../src/Dropline.Infrastructure/ReservationDb.cs) using `Database.MigrateAsync()`. EF tracks the original transaction body and the [restricted operations migration](../src/Dropline.Infrastructure/Sql/002_restricted_operations.sql) in its history. Never run the standalone SQL fixture first on this database.
2. The API can invoke `reserve_one` and `customer_reservations`. The worker can invoke `expire_one`. Neither can directly read or mutate reservation tables. The API has scoped grants on the account and audit tables. The migration login must never be passed to the HTTP host.
3. Both operations lock the drop before changing a reservation. Expiry looks up the immutable drop ID, locks that drop, then checks state and deadline again. Reconcile counters against active rows before upgrading any populated database. No migration from an untracked schema or destructive downgrade is supported.

## Historical baseline and target design

At revision b40ecd5, the C# reservation object and PostgreSQL functions are exercised separately. The SQL path locks a drop, inserts a reservation and increments the held count in one transaction. Expiry requires an explicit call. Neither path exposes an API.

The remaining sections describe the target design. The [BRD](BRD.md) records open policy decisions. The [security review](SECURITY.md) identifies gaps to address before connecting these components.

| Design decision | Reason | Cost or remaining question |
|---|---|---|
| Keep commerce rules in one application | Web and agent requests need consistent ownership and inventory checks | Changes to shared rules require regression checks on both channels |
| Use PostgreSQL for durable holds | A single transaction can protect a stock counter and the associated claim | A popular drop serializes writers on one row. Measure contention before adding complexity |
| Keep admission in Redis | Bound the number of buyers reaching contested rows | Loss of queue state affects fairness. Resolve D-05 before launch |
| Reconcile payments by durable reference | A remote capture can succeed even if its reply is lost | Unknown outcomes tie up stock and require an escalation policy under D-03 |
| Publish paid events through an outbox | Commit the order and its event together while the broker is unavailable | Delivery can repeat. The consumer must deduplicate |

## Boundaries

Keep one modular commerce application. Domain owns transitions, Application coordinates use cases, Infrastructure implements storage and external calls. REST and MCP map authenticated requests to the same handlers. This keeps inventory, budgets and orders inside one PostgreSQL transaction. Separate hosts for the mock payment provider and fulfillment let us exercise network failures. Run recovery, expiry and outbox workers with database leases and version checks so multiple replicas can cooperate.

Use C# and .NET 10, ASP.NET Core Identity with cookie authentication and antiforgery for browser writes, optional passkeys, EF Core migrations and explicit conditional SQL for contested rows. React and TypeScript use TanStack Query for server state and SSE for queue updates. Use Problem Details for REST and equivalent stable reason codes in MCP. Derive ownership from authentication on every request.

## Admission and inventory

1. Redis orders arrivals by a server sequence per drop. One customer shares a position across web and all agents. Joining again returns the same position. Admit starting at sale open. Both SSE and authenticated MCP polling can retrieve a short-lived admission token bound to customer and drop. Validate that binding and sale window on reserve. Rate-limit by customer, agent and IP.
2. Redis controls admission and caches availability. Remove the Lua stock counter and sweeper. PostgreSQL owns durable holds so a Redis restart cannot lose a reservation. Return 503 with Retry-After for new reservations during outages. Existing holds can check out. Rebuild availability from PostgreSQL. A lost queue requires rejoining unless its Redis persistence survives.
3. One drop sells one SKU in one currency. Store category and size on products. Snapshot the drop price at reservation. Use integer minor units and server time. Enforce quantity = 1, nonnegative held and sold, and held + sold <= total with widened arithmetic. A partial unique index on (customer_id, drop_id) covers all active and successful purchase attempts. Cancelled attempts remain available for audit and allow retry.
4. Reserve by conditional inventory increment and attempt insert in one transaction. Store hold ID, owner, drop, price, expiry, state and version. Default hold is two minutes. Bound expiry by drop end. Expiry and checkout compete on the same locked attempt. Only the winning transition updates counters. Expiry releases held stock once. Once payment starts, recovery owns the hold and the expiry job skips it.

## Agent authority

Resolve the hashed agent key to an active agent and owner. Require a valid signed mandate for agent reservations and checkout. Validate issuer, audience, signature, binding, currency, SKU, category and quantity against server data. Use established ES256 libraries and Key Vault in Azure. Keep tokens out of model context and telemetry. Treat catalog text as untrusted. The reference agent uses MCP through a credential-aware client and IChatClient so local and hosted evaluations exercise the same API.

Track reserved and spent amounts separately with nonnegative checks and reserved + spent <= maximum. Lock agent, mandate, drop inventory and reservation in that order wherever applicable. Reserve budget atomically at checkout. If spent + reserved including this request reaches the threshold, require approval for this exact attempt, amount and SKU. Every subsequent qualifying purchase needs its own approval. This covers split orders across drops. Approval never raises the hard cap.

The proposed approval window lasts up to two minutes from request, bounded by sale end and mandate expiry. D-02 limits review to the original reservation deadline. Denial, timeout or revocation releases pending stock and budget once. Recheck ownership, validity and limits under lock before committing payment initiation. That commit is the cutoff for revocation, expiry and sale close. Already authorized work can finish. Audit decisions including rejected requests after rollback. Only the owner can approve through the human UI.

## Payment and recovery

* Claim a unique idempotency key scoped to principal, channel and operation with a canonical request hash. Persist the attempt, payment intent and recovery work before external calls. Different payload returns 422. Concurrent retries return the same operation with 202 while pending and replay its final response afterward. A second key cannot start another payment on the same attempt.
* Authorize then capture outside transactions. The mock stores durable results keyed by attempt and operation and supports status lookup. Retry transient errors with bounded jitter and circuit breaking. After a timeout or crash, reconcile using that key. Unknown outcomes stay reserved for recovery or manual review. Never assume a timeout means failure.
* Only confirmed capture moves held to sold and reserved to spent, marks paid, saves the response and inserts order.paid in one transaction. A definitive authorization decline releases both. A definitive capture failure requires confirmed void or expiry of the authorization before release. Persist each transition with expected state and version. A late worker cannot apply it twice.
* Relay committed events to Kafka keyed by order ID. A crash after publishing can cause redelivery. Commit inbox deduplication and the fulfillment record together before acknowledging. Fulfill paid orders only. External shipping would require its own idempotency contract.

## Delivery and evidence

The optional Aspire launcher orchestrates the API and worker. The local delivery path uses PostgreSQL. Terraform checks the disposable Compose topology. Kafka and Azure remain future options. See [operations](OPERATIONS.md) for the configured workflow and its local equivalents.

Run 1,000 distinct buyers against 10 units for 20 rounds with successful payments. Assert 10 paid, no duplicate customers, charges or fulfillment, and no remaining holds. Also race expiry against checkout, approval against revocation, two purchases against one budget, and repeated requests against recovery after capture. Inject Redis, Kafka and provider outages. Check counters against attempts after recovery. Measure queue fairness by admission rank separately from purchase conversion. Publish actual k6 results with workload parameters and errors. Keep hardware details private. Never count unresolved payments as successful recovery.

## Sprint 8 local agent

See [MCP transport, credential boundaries and checkout sequence](MCP.md) for ADR-029 through ADR-031.

## Sprint 9 model and editor boundaries

[ADR-032 and ADR-033](LOCAL-AI.md) isolate query extraction from spending authority. The optional console adapter uses the Ollama HTTP API directly. The editor launches an independent read-only MCP process. See the [workflow diagrams](DIAGRAMS.md).

## ADR-034 · Separate extraction scoring from authorization tests

Run the [local evaluation](EVALUATION.md) as a console project sharing the production query adapter. The evaluation never constructs an MCP client. Exercise the [server controls](THREAT_MODEL.md) independently using the application test host, real disposable stores and a simulated payment worker. See the [two paths](DIAGRAMS.md).

## ADR-035 · Observe decisions without logging credentials

Register the agent response callback after routing and before rate limiting. The audit event contains the matched route template and status. It excludes the raw request path, query, headers and payload. This records early refusals even when no trusted mandate ID is available. The existing database event stream remains the source for attributable policy decisions.

## ADR-036 · Measure read traffic separately from order completion

Use local k6 for timed catalog requests and a bounded idempotency replay. The Node harness owns synthetic accounts, session cookies and disposable services. The console clients exercise MCP over stdio. Record purchase batch time through settlement and fulfillment. Compare the ledger with inventory and simulated payment records before reporting success. See [measurements](LOADTEST.md).

## ADR-037 · Inject failures at local process and transaction boundaries

The disposable Redis helper exposes an interrupt callback bound to its own child. The launcher stops only its own API and worker. A temporary database lock delays delivery independently of payment settlement. This uses the existing PostgreSQL outbox and requires no external broker or application fault switches. See [recovery scope](RESILIENCE.md).

## ADR-038 · Correlate durable order processing

Migration 010 adds an optional W3C parent to orders. When an API span is recorded, Npgsql sends a transaction-local setting and the command as separate batch statements. The order default copies the creating span once. A replay returns the existing order without replacing its parent. Approved delegated orders inherit the context of the action that actually creates the order.

A trigger makes the parent available within the worker statement before clearing the stored value on decline or fulfillment. The worker times the statement and attaches the resulting span after learning which row was selected. Settlement and delivery are siblings. Legacy and untraced rows can produce standalone worker spans. This keeps trace metadata out of the authorization and idempotency decisions.

## ADR-039 · Verify locally, package without deploying

The [workflow](../.github/workflows/verify.yml) validates the local dependency configuration, builds and tests with disposable services, then packages separate API and worker outputs. Only successful main pushes retain the package. Runtime configuration and deployment remain separate. The [operations guide](OPERATIONS.md) covers the local equivalents.

## ADR-040 · Verify checkout recovery in a real browser

Keep the storefront embedded in the API and install Playwright Core and axe only in the test folder. Exercise a trusted HTTPS origin with disposable services. Drop the first successful checkout response in the test browser, then compare the retry key and wait for worker fulfillment. This checks what a shopper sees when a server accepts a request but its response never arrives. The separate database tests cover duplicate settlement.

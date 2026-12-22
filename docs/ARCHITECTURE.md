# Dropline architecture and decisions

This is the implementation baseline. These are design decisions, not test results.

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

Track reserved and spent amounts separately with nonnegative checks and reserved + spent <= maximum. Lock agent, mandate, attempt and inventory in that order wherever applicable. Reserve budget atomically at checkout. If spent + reserved including this request reaches the threshold, require approval for this exact attempt, amount and SKU. Every subsequent qualifying purchase needs its own approval. This covers split orders across drops. Approval never raises the hard cap.

Allow one approval window of up to two minutes from request, bounded by sale end and mandate expiry. Denial, timeout or revocation releases pending stock and budget once. Recheck ownership, validity and limits under lock before committing payment initiation. That commit is the cutoff for revocation, expiry and sale close. Already authorized work can finish. Audit decisions including rejected requests after rollback. Only the owner can approve through the human UI.

## Payment and recovery

* Claim a unique idempotency key scoped to principal, channel and operation with a canonical request hash. Persist the attempt, payment intent and recovery work before external calls. Different payload returns 422. Concurrent retries return the same operation with 202 while pending and replay its final response afterward. A second key cannot start another payment on the same attempt.
* Authorize then capture outside transactions. The mock stores durable results keyed by attempt and operation and supports status lookup. Retry transient errors with bounded jitter and circuit breaking. After a timeout or crash, reconcile using that key. Unknown outcomes stay reserved for recovery or manual review. Never assume a timeout means failure.
* Only confirmed capture moves held to sold and reserved to spent, marks paid, saves the response and inserts order.paid in one transaction. A definitive authorization decline releases both. A definitive capture failure requires confirmed void or expiry of the authorization before release. Persist each transition with expected state and version. A late worker cannot apply it twice.
* Relay committed events to Kafka keyed by order ID. A crash after publishing can cause redelivery. Commit inbox deduplication and the fulfillment record together before acknowledging. Fulfill paid orders only. External shipping would require its own idempotency contract.

## Delivery and evidence

Aspire orchestrates local services and OpenTelemetry traces. Use classic Kafka consumer groups. Terraform describes an optional Azure demo environment. Keep deployment and paid evaluations opt-in. CI runs domain tests, PostgreSQL and Redis Testcontainers races, payment crash tests, deterministic agent scenarios and a browser smoke test. Keep model evaluation results separate from enforcement tests.

Run 1,000 distinct buyers against 10 units for 20 rounds with successful payments. Assert 10 paid, no duplicate customers, charges or fulfillment, and no remaining holds. Also race expiry against checkout, approval against revocation, two purchases against one budget, and repeated requests against recovery after capture. Inject Redis, Kafka and provider outages. Check counters against attempts after recovery. Measure queue fairness by admission rank separately from purchase conversion. Publish actual k6 results with hardware and errors. Never count unresolved payments as successful recovery.

# Security review and threat model

[Documentation](README.md) / Security

[Checkout and fulfillment controls](CHECKOUT.md) cover duplicate payment attempts, foreign access and duplicate deliveries. The demo methods are public synthetic switches. Never enable them for real goods.

The [agent identity boundary](AGENT-IDENTITY.md) separates customer sessions from agent bearer keys. An agent also needs a [signed mandate](MANDATES.md) to request a purchase. The service checks the token digest and locks the live policy before counting pending, processing and paid amounts. Owner decisions require a session and CSRF protection. Owners should revoke exposed keys immediately. The local API allows 60 agent requests per source IP per minute per process. Do not log bearer headers or credential issuance responses.

**Review basis** — Local Sprint 3 implementation and [flash-sale threat review T-11 through T-22](FLASH-SALES.md) and proposed architecture. The [identity tests](../tests/Dropline.IntegrationTests/IdentityTests.cs) and [recovery tests](../tests/Dropline.IntegrationTests/RecoveryTests.cs) use a disposable database. No penetration test, compliance certification or independent security approval has occurred.

**Decision** — Keep the baseline local with synthetic data. Before a shared service is exposed, resolve identity binding, database permissions, transaction ordering and recovery evidence. Review the agent channel separately before enabling it.

## Assets and trust boundaries

| Boundary | What could be lost | Required enforcement |
|---|---|---|
| Browser to REST | Account, order history, queue position | Authenticate sessions, protect browser writes against forgery and derive the customer on every request |
| Agent to MCP | Owner authority, remaining budget, credentials | Resolve an active agent, verify signed scope, constrain tools and check current database state |
| Catalog and model to commerce | Integrity of item, price and buyer intent | Treat descriptions and tool arguments as untrusted. Read price and scope from authoritative records |
| Application to PostgreSQL | Stock, order state, ledger and decision history | Limit roles, enforce constraints, serialize competing transitions and audit decisions |
| Checkout to mock provider | Payment outcome | Use stable operation references and reconcile unknown results |
| Outbox to Kafka and fulfillment | Paid-order evidence and delivery uniqueness | Limit publishers and consumers, validate event identity and deduplicate effects |
| Services to diagnostics | Tokens, buyer data and decision details | Allowlist fields, redact before export and limit read access |

The [diagrams](DIAGRAMS.md) show where each decision belongs. The fixture creates temporary credentials. They identify database roles and do not authenticate shoppers. Keep connection strings out of test output. The optional local Aspire launch profile uses loopback HTTP and must stay on a trusted development machine.

## Source review findings

Priority describes how urgently a finding must be addressed before the relevant feature is exposed. It is not a score for an internet-facing vulnerability.

| Finding | Observation and consequence | Required closure |
|---|---|---|
| F-01 · Read path verified | A validated session supplies the customer UUID. Foreign and missing reservation reads return 404. The API database role is trusted to pass the correct owner | Reservation writes now check authenticated admission. The API remains trusted to verify Redis and supply the right customer. Orders and agent checks remain open under API-01 |
| F-02 · Verified in disposable database | [Migration 002](../src/Dropline.Infrastructure/Sql/002_restricted_operations.sql) fixes the function search paths and restricts execution. The API and worker cannot invoke each other's functions. Direct counter writes, reservation reads and deletes, and public schema creation were denied | Keep the public schema trusted. Verify the grants on each new environment. Standalone migration 001 remains a privileged historical fixture only |
| F-03 · Partially addressed | Migration 002 makes expiry lock the drop before changing a reservation. The .NET race overlaps duplicate attempts with expiry for 20 rounds | Preserve lock order for payment initiation. Test expiry against persisted checkout and define transaction-abort recovery when checkout exists |
| F-04 · Before payment | [Domain transitions](../src/Dropline.Domain/Reservation.cs) are in memory. SQL constrains status names but has no payment transition procedure, provider record or recovery worker | Persist expected-state transitions and payment references. Verify PAY-01 and PAY-02 before reporting charges |
| F-05 · Partially verified | API audit inserts use fixed event codes and opaque references. Tests deny audit reads, updates and deletes. Captured logs and audit rows passed the synthetic password, cookie and reset-token check | Resolve D-04 and verify all telemetry destinations and backup access before real data |
| F-06 · Partially addressed | The [shared launcher](../tests/ReservationRace/database.mjs) wraps startup in cleanup and uses native PostgreSQL control on Windows x64. Normal teardown was verified | Exercise interrupted startup, shutdown failure and fresh-clone setup in DEV-01. Retain a cluster for inspection if shutdown fails |

For the permissions review, PostgreSQL documents [default object privileges](https://www.postgresql.org/docs/18/ddl-priv.html). Check function execution separately from table access. Function execution alone does not establish permission to change underlying tables. For F-03, see [PostgreSQL lock ordering](https://www.postgresql.org/docs/18/explicit-locking.html). For F-01, apply the [OWASP authorization guidance](https://cheatsheetseries.owasp.org/cheatsheets/Authorization_Cheat_Sheet.html) at every entry point.

## Threats and verification

| ID | Failure or misuse | Control and state | Evidence required |
|---|---|---|---|
| T-01 | Duplicate or excess holds | Partial. Drop lock, one-unit constraint and partial unique index exist. Only the SQL path was exercised | DB-01, DB-02, API-01 |
| T-02 | Queue bypass or starvation | Planned. One customer rank, signed time-bound admission, per-customer and agent limits, visible reconnect policy | Q-01, UI-01 |
| T-03 | Expiry releases a unit during payment | Partial. The SQL race covers reservation versus expiry. Payment initiation remains an in-memory guard | DOM-01, DB-02 |
| T-04 | Retries or a crash duplicate a payment | Planned. Bind key to caller, operation and payload. Reconcile by provider reference before release | PAY-01, PAY-02 |
| T-05 | Duplicate or invalid fulfillment | Planned. Validate paid state and atomically store inbox and fulfillment effect | EVT-01 |
| T-06 | Agent exceeds scope, follows catalog instructions or overspends | Signed authority, live binding, scope and atomic spending checks implemented locally. Model attack evaluations remain pending | AG-01, AG-03 |
| T-07 | Split orders, stale approval or revoked authority | Cumulative threshold, attempt-specific decisions, timeouts and revocation verified locally | AG-02 |
| T-08 | Foreign order read or unauthorized decision | Planned. Scope queries to the authenticated actor. Only the human owner can approve. Avoid disclosing foreign resource existence | API-01, AG-02 |
| T-09 | Credentials reach a log, model or support transcript | Planned. Keep keys in the client adapter, redact before collection and test denial paths | SEC-01 |
| T-10 | Unsafe dependencies or leftover test resources | Partial. Dependency lock and cleanup exist. Review package changes and verify clean teardown | DEV-01 |

## Sprint 2 limits

Cookie validation checks the session on each API request. A disabled customer or expired session loses access. If storage is unavailable, protected operations fail. The database failure test temporarily removes session read privileges. It does not simulate every network outage. Recovery delivery is local and opt-in. The developer must protect and remove any pickup files. No email address is verified. Do not use real customer records.

Rate limits are per process. The API can update Identity fields and is a trusted service. Review role separation, Data Protection key storage and rotation, distributed throttling, recovery delivery and audit retention before any shared deployment. The redaction test samples application logging and audit rows only.

## Authorization policy for the planned service

| Action | Shopper | Agent | Background worker |
|---|---|---|---|
| Join or reserve | Own account, valid admission to reserve | Same queue as owner, active agent and in-scope mandate to reserve | Denied |
| Checkout | Own eligible hold | Own delegated hold, valid scope, remaining budget and approval when required | Recovery only for a persisted intent |
| View order | Own orders | Only orders attributed to that agent | Minimum fields for assigned job |
| Approve, deny or revoke | Human owner only | Denied | May expire pending decisions only |
| Release or fulfill | No direct database access | No direct database access | Authorized transition only, checked against current state |

Deny other operations by default. Invalid credentials, failed authorization and missing resources must have distinct internal reasons even where external responses are identical. On authorization-store failure, reject new privileged work. Preserve unresolved payment records for reconciliation.

## Data handling and response

- **Secrets** — Keep session cookies, bearer keys, signing material, signed mandates and provider tokens out of Git, URLs, logs, traces, screenshots and model prompts. Use local secret storage for development. Rotate exposed credentials and invalidate affected sessions.
- **Customer information** — Use synthetic fixtures. Minimize identifiers in event payloads. Restrict access to order history and audit records. Resolve retention, deletion and backup handling before collecting real user data.
- **Decision records** — Proposed fields are UTC time, correlation ID, pseudonymous actor ID, action, resource reference, outcome and reason code. Restrict modification and log access. Persist denials even when business transactions roll back. Verify that logging failures cannot turn denial into permission.
- **Suspected incident** — Restrict the affected operation, preserve redacted evidence and identify the affected interval. Reconcile payment and inventory before reopening. Assign a reviewer, record the decision and add a regression case using the [SDLC procedure](SDLC.md).

Revisit this review when adding an endpoint, identity provider, event consumer, model, telemetry destination, database role or external payment integration. Record an owner and review date for each accepted residual risk. None has been accepted here.

## Sprint 8 local agent

See [MCP transport, credential boundaries and checkout sequence](MCP.md) for ADR-029 through ADR-031.

## Sprint 9 model and editor controls

The [preview path](LOCAL-AI.md) accepts one literal search term. The model has no tool dispatcher. The read-only MCP process checks its mode for each write. An editor with access to genuine credentials remains trusted because the same credentials could be used outside that process. Use temporary synthetic accounts, review the workspace command before starting it and revoke credentials after the demo. A remote chat provider could receive tool responses if connected separately.

## Sprint 10 agent controls

See the [threat model and 16-case acceptance matrix](THREAT_MODEL.md) for trust boundaries, observable decisions and log coverage. The [local evaluation](EVALUATION.md) records search-term accuracy separately from authorization. Do not treat successful text extraction as proof of safe purchases.

## Sprint 11 local benchmark boundaries

The [launcher](../load/run.mjs) uses synthetic identities, loopback HTTPS and temporary database credentials. The replay subprocess receives a short-lived test session through its process environment. A local process with sufficient access could read it. Run on a trusted test host. Keep TLS checks enabled and never use production data. The published aggregate JSON excludes cookies, mandates, session and customer IDs, machine names and raw logs. k6 usage reporting is disabled for the runs.

## Sprint 12 telemetry and delivery

Treat trace context as untrusted correlation data. It never authorizes an operation. The custom API spans use route templates and response status, and worker names come from fixed operations. The [trace smoke test](../tools/trace-smoke.mjs) scans in-memory exports for synthetic credential markers. This is a regression check, not a guarantee about arbitrary third-party logging. Keep dashboard login URLs, runtime logs and configuration private. Do not forward local ports. The [workflow](../.github/workflows/verify.yml) uses pinned actions, a read-only repository token and isolated test data. It has no deployment credentials.

## Sprint 13 · Local release review

All 16 cases in the [security matrix](THREAT_MODEL.md) passed within the integration suite. NuGet reported no known vulnerable packages across 14 projects including transitive dependencies. Both npm audits returned zero findings. This is a point-in-time check. Repeat before distribution.

The browser suite runs on localhost with a temporary profile, synthetic credentials and normal TLS validation. Axe runs only inside the test browser. Keep the browser profile, agent keys, dashboard links and local service logs private. The README screenshot shows the anonymous catalog. Review package contents independently of the automated layout check.

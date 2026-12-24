# Business requirements document

[Documentation](README.md) / Business requirements

**Decision requested** — Review the scope and success measures before extending the reservation engine. The priorities below are proposed. This document records no stakeholder sign-off.

## Problem and desired outcome

A limited sale can receive far more requests than available units. A shopper may see an item, retry during a timeout and also have an agent acting on their behalf. Treating these as independent buyers creates unfair access. Mistaking a payment timeout for a failure can cause a second charge or release stock that was already purchased.

Dropline should let a customer understand whether they are waiting, holding stock, awaiting approval or paid. The merchant should be able to reconcile every unit and explain each payment decision. An agent may act only within authority granted by the customer.

## Stakeholders

| Stakeholder | Decision or need | Evidence of value |
|---|---|---|
| Shopper | Can I still buy, and was I charged? | Visible deadline, stable order reference and definitive outcome |
| Customer delegating a purchase | What may this agent spend, and can I stop it? | Scope, remaining budget, revocation cutoff and decision history |
| Merchant | Can I promise delivery without exceeding stock? | Paid orders reconcile to sold units and captured amounts |
| Support and operations | What happened when a dependency failed? | Correlated, redacted history and a recovery procedure |
| Security reviewer | Can a caller exceed its authority? | Negative tests at each boundary and documented residual risks |

## Outcomes and measurement

| ID | Priority | Success measure | Decision if missed |
|---|---|---|---|
| BR-01 Inventory integrity | Core | Zero invalid counter snapshots or duplicate active claims. With 10 available units and 1,000 eligible requests, exactly 10 distinct holds in each of 20 healthy rounds | Block release on any mismatch |
| BR-02 Fair access | Core | One position per customer per drop across channels. Zero unexplained admission inversions in a controlled queue replay | Investigate by server sequence and eligible set |
| BR-03 Payment integrity | Core | At most one capture and one fulfillment per paid order. No fulfillment without capture. All ambiguous outcomes visible for recovery | Stop affected checkout until reconciled |
| BR-04 Delegation | Agent release | Zero successful out-of-scope purchases. Reserved plus spent never exceeds the mandate cap | Disable agent checkout on violation |
| BR-05 Accountability | Both | Every tested authorization decision has a reason and correlation ID. Zero credentials in captured logs, traces or model inputs | Block affected release and assess exposure |
| BR-06 Reproducibility | Both | Run documented checks from a fresh clone with no paid accounts, real cards or cloud provisioning | Repair instructions or dependencies |

For the later 500-unit, 10,000-buyer demonstration, report attempted, admitted, reserved, paid, rejected and unresolved counts separately. Measure latency percentiles at the API and compare admission rank by channel. A buyer who leaves the queue does not count as a rejection. Throughput and recovery-time targets remain open until a repeatable environment is specified.

## Sprint 2 scope under BR-05

Customers need a private view of their reservations and a way to end access on another device. Success means one linked profile per registered login, no foreign reservation disclosure in the ownership tests, and denial on the next protected request after revocation. Recovery uses synthetic accounts and a local delivery option. Real outbound email and inventory-changing HTTP requests remain outside this milestone. See [UR-16 through UR-23](REQUIREMENTS.md).

## Delivery boundaries

1. **Reservation baseline** — one SKU and one currency per drop, integer minor amounts, one unit per customer. A hold is temporary and has no payment effect.
2. **Core release** — authenticated storefront, shared admission, durable holds, mock checkout, recovery, fulfillment deduplication and operational evidence.
3. **Agent release** — agent registration, signed spending permissions, approvals, MCP tools, audit history and adversarial evaluations.

Real payments, shipping integrations, multi-region operation, full product administration and claims of payment-protocol certification are outside this plan. Keep all work local and free unless the owner separately authorizes a change.

## Decisions that affect the customer

| Policy | Proposed rule | Trade-off |
|---|---|---|
| Hold duration | Two minutes maximum, capped at sale close | Short holds return inventory quickly but may disadvantage slower buyers |
| Approval | One bounded decision window. Show the exact deadline, price, SKU and agent | Waiting ties up a unit. No repeated extensions |
| Revocation | Prevent new payment initiation after revocation commits. Reconcile payments already initiated | The UI must explain that an in-flight purchase may finish |
| Lost queue state | Fail closed and explain rejoining if the queue cannot be recovered | Prior position can be lost. Review fairness before launching |

## Open decisions

| ID | Owner role | Resolve before |
|---|---|---|
| D-01 | Product and accessibility | Storefront design — define keyboard, countdown warning and additional-time behavior within stock limits |
| D-02 | Product and engineering | [ADR-028](MANDATES.md) limits approval to the earlier of mandate expiry and the original hold deadline, capped by sale close |
| D-03 | Operations | Failure testing — set maximum unresolved payment age, escalation owner and recovery objective |
| D-04 | Security and product | Persistent user data — set retention periods for audit, idempotency, payment and telemetry records |
| D-05 | Product | Queue launch — local decision in [ADR-020](decisions/ADR-020-redis-recovery.md). Restart the queue after full loss and preserve database holds |

See [requirements](REQUIREMENTS.md) for executable examples and [evidence](EVIDENCE.md) for measured results.

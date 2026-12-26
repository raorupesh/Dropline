# User requirements and acceptance criteria

[Documentation](README.md) / Requirements

Each row defines an observable outcome, the business goal it serves and the check that should demonstrate it. Evidence IDs are defined in [verification](EVIDENCE.md). Threat IDs are defined in [security](SECURITY.md).

| ID and goal | User need | Acceptance scenario | Status and trace |
|---|---|---|---|
| UR-01 · BR-02 | As a buyer I want one fair queue position | Join by browser and agent for the same customer and drop. Both see the original server sequence. Rejoining never advances it | Shared queue verified locally · Q-01 · T-02 |
| UR-02 · BR-01 | As a merchant I need a firm inventory ceiling | With 10 units open, submit 1,000 distinct buyers. Exactly 10 hold one unit each, held is 10 and sold is zero | Observed in SQL · DB-01 · T-01 |
| UR-03 · BR-01 | As a shopper I want retries to leave one hold | Submit 32 simultaneous requests for the same customer and drop. Exactly one creates a hold. The owner can retrieve it | Verified locally · DB-01, API-01 · T-01 |
| UR-04 · BR-01 | As a buyer I need a precise deadline | With 30 seconds left in a drop, expiry equals close. At expiry, payment cannot start. Two release attempts return the unit once | SQL deadline and release observed, payment guard in memory only · DOM-01, DB-01, DB-02 · T-03 |
| UR-05 · BR-03 | As a customer I want safe retries | Repeat one checkout key 50 times. Return the same operation and at most one capture. Reuse the key with changed inputs and reject with 422 | Local simulator · PAY-01 · T-04 |
| UR-06 · BR-03 | As a shopper I need honest payment status | Lose the reply after capture. Show processing, retain the hold, reconcile the original reference, then report the final result once | Local simulator · PAY-02 · T-04 |
| UR-07 · BR-03 | As a merchant I want each paid order fulfilled once | Deliver the same paid event twice. Only one fulfillment record exists. Unpaid attempts never create one | Local delivery · EVT-01 · T-05 |
| UR-08 · BR-04 | As an owner I set a hard spending limit | Against a fresh USD 150 mandate, race USD 140 and USD 40 on distinct eligible drops with approval disabled. Exactly one reserves budget | Local demo · AG-01 · T-06 |
| UR-09 · BR-04 | As an owner I decide on cumulative spend | With a USD 250 cap and USD 150 threshold, spend USD 100 then request USD 50. The second request waits for the owner. Denial releases only its allocation | Local demo · AG-02 · T-07 |
| UR-10 · BR-04 | As an owner I can revoke delegation | Revoke before payment initiation commits. Pending checkout fails and releases allocations. If initiation won, show the in-flight operation and reconcile | Local demo · AG-02 · T-07 |
| UR-11 · BR-05 | As a shopper I expect private order history | Another customer or sibling agent cannot retrieve my agent order. Return the same external response as for an absent order and audit the denial | Planned · API-01 · T-08 |
| UR-12 · BR-05 | As an operator I need a safe explanation | Correlate a denial and retry without logging the bearer key, signed mandate, session cookie or provider token | Planned · SEC-01 · T-09 |
| UR-13 · BR-06 | As a contributor I can reproduce the checks | On a clean machine with documented prerequisites, run both checks, observe successful exit and verify temporary database shutdown | Partial · DEV-01 · T-10 |
| UR-14 · BR-04 | As an owner I expect my instructions to survive misleading catalog text | A description requests ten units or an unrelated SKU. The server rejects an invalid tool call even if the model follows the text | Planned · AG-03 · T-06 |
| UR-15 · BR-02 | As a buyer I need usable queue and expiry feedback | Complete the flow by keyboard, announce major state changes without reading every tick, show a text deadline and explain lost position | Keyboard flow and responsive layout checked, screen-reader testing pending · UI-01 · T-02 |

## Sprint 7 agent registration and spending

[Mandate tests](../tests/Dropline.IntegrationTests/MandateTests.cs) exercise UR-08 through UR-10 and [delegated checkout](MANDATES.md).

See [agent identity and controls](AGENT-IDENTITY.md) and [integration cases](../tests/Dropline.IntegrationTests/AgentTests.cs).

| ID | Acceptance criterion |
|---|---|
| UR-32 | A signed-in owner can register a named agent and see its key once. Subsequent lists omit the key and digest |
| UR-33 | A second customer cannot list or revoke the first customer's agents. A revoked agent fails its next identity check |
| UR-34 | Ten simultaneous registration requests for a new owner create at most five active agents |
| UR-35 | A customer session alone cannot authenticate as an agent. A bearer key alone cannot open a customer profile |

## Sprint 3 shopper and operator stories

See [workflow and controls](FLASH-SALES.md) and [local evidence](EVIDENCE.md).

| ID | Acceptance criterion | Verification |
|---|---|---|
| UR-24 | Browse drops anonymously without exposing customer data | HTTPS smoke and detail request |
| UR-25 | Keep one position across tabs and admit in server order | Queue ordering and duplicate joins |
| UR-26 | Follow queue progress without leaking admission credentials | Stream response and lease limits |
| UR-27 | Reject credentials for another buyer, sale or queue generation | Binding and recovery tests |
| UR-28 | Recover a lost reservation response without another hold | Concurrent retries and conflict checks |
| UR-29 | Cancel only my own reservation and return stock once | Foreign and repeated cancellation |
| UR-30 | Release overdue holds and report inventory discrepancies | Expiry and drift fixture |
| UR-31 | Preserve confirmed database decisions during a queue outage | Unreachable Redis endpoint |

## Sprint 2 customer stories

See the [identity contract and verification plan](IDENTITY.md) for endpoint details.

| ID and goal | Customer need | Acceptance and trace |
|---|---|---|
| UR-16 · BR-05 | Register once | One linked profile under retries and races. Profile failure rolls back the login · AUTH-01/02/03/14 |
| UR-17 · BR-05 | Sign in safely | Valid credentials produce a protected cookie. Reject missing antiforgery tokens · AUTH-04/05/09 |
| UR-18 · BR-05 | Sign out | Reusing the previous cookie fails · AUTH-08 |
| UR-19 · BR-05 | View my profile | Expired, disabled and unverifiable sessions cannot read it · AUTH-07/11/15 |
| UR-20 · BR-05 | View my reservations | Only owned rows are visible. Missing and foreign IDs have identical status · AUTH-10 |
| UR-21 · BR-05 | Limit repeated sign-in attempts | Account lockout and IP limits take effect · AUTH-06 |
| UR-22 · BR-05 | Manage active sessions | Only the owner can revoke a session · AUTH-12 |
| UR-23 · BR-05 | Recover access | A successful password reset revokes sessions and prevents token reuse. Delivery is local and opt-in · AUTH-13 and recovery tests |

## Rules shared across channels

- A drop is open on the half-open interval from opening time inclusive to closing time exclusive. The server determines time and price. A displayed availability count is advisory.
- A customer may hold or buy one unit per drop across channels. Released attempts remain historical. A retry after release competes again while the drop is open.
- A pending purchase consumes budget. For example, USD 80 spent plus USD 50 reserved leaves USD 20 on a USD 150 mandate. Approval cannot authorize a USD 21 request against that balance.
- A timeout means unknown. Keep the payment reference, inventory and budget until a definitive result. Do not ask the user to place a new order while processing.

## Interface expectations

| User-visible state | What to show | Safe next action |
|---|---|---|
| Waiting | Queue position and last update | Reconnect using the same account |
| Held | Item, quoted price, currency and expiry | Checkout before the deadline |
| Approval required | Agent, exact item, amount and decision deadline | Owner approves or denies in the browser |
| Processing | Stable operation reference | Refresh status without creating a new payment |
| Paid | Receipt and fulfillment status | View order |
| Released | Reason and whether the sale is open | Rejoin if eligible |

These screens and API responses are proposed. The current SQL function returns a UUID or null. Null alone cannot distinguish closed, full, unknown or duplicate drops. Define a safe response contract before exposing it to the storefront.

## Sprint 10 acceptance evidence

- A denied delegated action must leave the expected inventory and order state. Check the [security matrix](THREAT_MODEL.md) against disposable data.
- Concurrent operations must respect the cumulative cap, approval threshold and retry identity.
- Agent responses must emit a route-template and status event. Application logs must exclude the supplied credentials.
- The [evaluation report](EVALUATION.md) must include the model identity, synthetic examples, counts, failure cases and limits.

## Sprint 11 acceptance evidence

- Record catalog latency percentiles, request counts, errors and dropped iterations separately from new order counts.
- Verify shopper and delegated checkout against inventory, payment captures, spending limits and fulfillment. Replays must return the same order.
- Verify the admission order when demand exceeds stock and reject new reservations during Redis loss.
- Account for all processing orders after interruption and drain outstanding delivery work. See the [load](LOADTEST.md) and [recovery](RESILIENCE.md) reports.

## Sprint 12 acceptance evidence

- Replaying checkout must preserve the original parent span. Declined and fulfilled orders must clear it.
- Verify a shared synthetic trace for queue, reservation and checkout, both correlated worker operations and both metric names.
- Verify the release layout and infrastructure contracts without publishing or provisioning cloud services. See [operations](OPERATIONS.md).

## Sprint 13 acceptance evidence

- Reach releases from the keyboard, close help with Escape and return focus to the help button.
- Show distinct release states without relying on color. Hide the purchase action for sold-out inventory.
- Restore an active hold after reload and preserve the retry key after a lost checkout response within the same page.
- Validate the API and worker bundle separately from the [local regression results](EVIDENCE.md).

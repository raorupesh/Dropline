# Accomplishments and verification record

[Documentation](README.md) / Engineering evidence

## Sprint 7 - Agent identity, signed mandates and approvals

An isolated build passed with zero warnings and errors. Nine domain checks, two unit tests and 38 integration tests passed. The [HTTPS smoke test](../tools/dev.mjs) reached shopper fulfillment. A second owner issued a signed permission. A cookie-free agent submitted two purchases. The owner denied the first and approved the second. The test checked reserved and spent amounts before and after each decision, then revoked the permission and agent.

[Agent tests](../tests/Dropline.IntegrationTests/AgentTests.cs) verified owner separation, antiforgery, omission of credentials from listings, bearer and session separation, idempotent revocation and audit counts. Ten concurrent registration requests for one owner produced five registrations and five conflicts. A simulated DOM check exercised literal rendering of agent names, clearing the one-time key on panel close and revocation. A second simulated DOM check exercised the permission form, threshold validation, hiding the signed permission, literal text rendering, balances, approval, denial and revocation. No screen reader or live browser was used for the new panels.

[Mandate tests](../tests/Dropline.IntegrationTests/MandateTests.cs) exercised the following cases against disposable Redis and PostgreSQL.

- AG-01. USD 140 and USD 40 requests raced against a USD 150 cap. One was accepted, the other conflicted and only one order existed. A sibling agent, altered token and out-of-scope SKU were refused.
- AG-02. USD 100 spent plus USD 50 requested hit the USD 150 threshold. Denial left USD 100 spent and zero reserved. The API rejected a foreign owner, missing CSRF, a missing decision and an agent acting as approver.
- Five simultaneous retries after shared queue admission returned the same pending attempt. Revoking the mandate twice freed the unit without creating an order. The agent could still authenticate.
- A forced overdue decision released inventory. Revoking the agent released another pending attempt while an already approved purchase settled successfully.

These checks cover a local simulation. They do not establish multi-instance signing, external payment handling or model resistance to malicious instructions.

## Storefront browser review

The local HTTPS build passed 30 integration cases including four storefront asset tests. In the browser a synthetic shopper opened and dismissed the dialog with Escape, registered, joined Ridge Runner, received live admission, reserved and cancelled, rejoined and completed a simulated checkout. Fulfillment appeared on the page. Signing out and signing back in restored the paid reservation.

At viewport widths of 320, 360 and 1280 CSS pixels the document width matched its available width. At 360 pixels the checkout and cancellation controls each measured 284 by 48 CSS pixels. The browser accessibility tree exposed distinct product actions and keyboard focus moved from queue status to reservation and checkout. These checks exclude screen-reader audio, physical device testing and formal accessibility certification. See the [storefront walkthrough](STOREFRONT.md).

## Sprints 4 and 5 - Local checkout and fulfillment

The warning-as-error build passed with zero warnings. Nine domain checks, two unit tests and 27 integration cases passed. The HTTPS smoke test registered a shopper, joined the queue, reserved and cancelled, rejoined and reserved again, then polled the new order until paid and fulfilled.

[Checkout tests](../tests/Dropline.IntegrationTests/CheckoutTests.cs) verified the following outcomes.

- PAY-01. Fifty concurrent submissions returned one order location. Changed inputs returned 422. Foreign ownership returned 404. A different key could not charge the same hold.
- PAY-02. After the simulated decision committed, processing survived the expiry sweep. Two worker instances resumed settlement with one capture record and one sold unit. A decline released inventory and an expired hold failed checkout.
- EVT-01. Injecting another delivery for the same event produced one fulfillment. Declines produced no paid event.

The [upgrade test](../tests/Dropline.IntegrationTests/FulfillmentUpgradeTests.cs) starts at migration 005 with a paid, a declined and a processing order. Applying migrations twice queues only the paid order. Settling the pending payment and running delivery twice leaves two fulfilled orders and no delivery for the decline.

[Simulation limits](CHECKOUT.md) include a shared database and synthetic payment outcomes. No external capture, broker outage, shipping action or multi-host failover was tested.

## Sprint 3 - Local verification

Working tree based on 8ef2b4d. All 11 projects built with zero warnings or errors. Nine domain checks, two unit tests and 24 integration tests passed, with no skips. The [six new cases](../tests/Dropline.IntegrationTests/FlashSaleTests.cs) exercise real Redis and PostgreSQL.

| Check | Observed result |
|---|---|
| Queue order | 1,000 distinct positions. Duplicate joins retained rank. The first 50 were admitted in order. A third stream lease was denied |
| API boundary | Anonymous access, missing antiforgery, forged and foreign credentials were rejected. The admission event omitted the token |
| Retry and release | 50 concurrent identical submissions returned one consistent 201 response. Conflicting key reuse failed. Foreign cancellation failed and owner cancellation was repeatable |
| Recovery | Lost queue state invalidated prior credentials. With an unreachable Redis endpoint, recorded results and owner cancellation survived. Expiry released once and drift was reported without automatic repair |
| HTTPS smoke | The [launcher](../tools/dev.mjs) started separate API and worker processes. A synthetic shopper registered, signed in, joined, gained admission, reserved and cancelled |
| SQL regression | All 20 rounds passed with 1,000 requests for ten units per round against the original SQL fixture |

The SQL workload excludes HTTP and payments. The queue test measures ordering, with no throughput target. Recovery tests simulate state loss, connectivity failure and worker replacement. Live failover, sustained load, multi-host key sharing, stream revocation under load and payment settlement remain unverified.

## Sprint 2 · 2026-12-23

Local Windows x64 working tree based on 158a1d1. The ten-project .NET 10 build passed with warnings treated as errors. Nine domain checks, two unit tests and 18 integration cases passed with zero failures or skips. The separate PostgreSQL baseline passed all 20 rounds with ten holds per round. No charge or fulfillment was attempted.

| Test group | Observed result |
|---|---|
| [Identity](../tests/Dropline.IntegrationTests/IdentityTests.cs) | Concurrent and repeated registration produced one profile. A forced profile failure rolled back the user. Valid login issued a secure cookie. Unprotected writes and mapped plaintext requests were rejected |
| Session and ownership | Logout prevented replay. Expired, disabled and unverifiable sessions were denied. Another customer could neither see a reservation nor revoke its owner's session |
| [Recovery and audit](../tests/Dropline.IntegrationTests/RecoveryTests.cs) | Reset revoked existing access, rejected token reuse and accepted the new password. The test generated the token using the trusted Identity service. File delivery and outbound email were not tested. Synthetic secrets were absent from sampled logs and audit rows |
| Regression | Seven existing reservation and health cases passed after a third migration. The integration fixture and local launcher share the disposable bootstrap |
| Live loopback HTTPS | The [launcher](../tools/dev.mjs) started a temporary database and a real Kestrel process. Readiness and antiforgery returned 200, anonymous profile access returned 401 and the launcher exited successfully. Node used the public development certificate as a process-local trust anchor |

The first run returned 400 instead of 404 for an unmapped route. Restricting transport enforcement to mapped API endpoints fixed the regression. The subsequent build also caught two test-analyzer diagnostics. Both were corrected before the final run. See [identity checks](IDENTITY.md) for acceptance criteria.

## Historical baseline

**Run date** — 2026-12-22. Sprint 1 working tree based on 8437ea2. The first reservation implementation was b40ecd5. These are local Windows x64 results. No release, production workload or independent security review is implied.

## Sprint 1 verification

| Check | Final result | What was exercised |
|---|---|---|
| Solution build | 9 projects, 0 warnings, 0 errors | Pinned dependencies restored, then built with warnings treated as errors |
| DOM-01 | 9 of 9 passed | In-memory lifecycle and invalid quantities |
| [Application unit tests](../tests/Dropline.UnitTests/ReservationTests.cs) | 2 passed, 0 skipped | Missing identifiers and cancellation before dispatch |
| [.NET integration tests](../tests/Dropline.IntegrationTests/ReservationTests.cs) | 7 passed, 0 skipped | Real PostgreSQL 18, restricted roles, transaction rollback, time boundaries, migrations and in-process HTTP checks |
| DB-01 | 20 of 20 rounds passed | Separate Node baseline with migration 001 only |
| Cleanup | Both Node commands exited 0 | No remaining test directories matching the shared launcher's prefix |

### Integration coverage

1. Applied both migrations to a fresh database and invoked the migrator again. Two applied, none pending.
2. Submitted 1,000 distinct customers through the .NET reserve use case for 10 units. Exactly 10 succeeded. The held count matched 10 distinct customer rows and sold was zero.
3. In 20 rounds, raced 16 duplicate claims against two attempts to expire the original claim. One release won. Depending on order, zero or one immediate replacement succeeded. After retry if needed, exactly one active claim remained.
4. Rejected an already closed sale and capped a hold at the close of a drop with 30 seconds left.
5. Rolled back a successful reservation inside an explicit transaction. No held units or active claims remained.
6. Verified direct table operations, public schema creation and cross-role execution fail with PostgreSQL insufficient privilege. The authorized use cases succeeded separately.
7. Liveness returned 200. Readiness returned 503 for missing configuration and for a worker login, then 200 for the API login. A reservation POST returned 404 in every configuration.

**Corrections during verification** — The initial restore reported dependency advisories. Updated and pinned packages restored without reported advisories. Enabling the Aspire CLI bundle cleared the build warning. The initial test runner reported an artifact-directory fallback. The final run with test SDK 18.7.1 in a regular Windows environment completed without that message.

The first seven passing assertions were followed by a stalled Windows shutdown. The first native launch attempt also timed out with inherited process handles. The [shared launcher](../tests/ReservationRace/database.mjs) now uses PostgreSQL's native control utility on Windows x64 with bounded waits and independent handles. Both suites subsequently completed with normal teardown.

**Limits** — The Docker engine was unavailable, so the Testcontainers path was not run. The Aspire project compiled. The dashboard and end-to-end AppHost startup were not exercised. The host tests used ASP.NET Core's in-process test server. No authenticated endpoint or persisted payment exists.

## What works today

| Accomplishment | Evidence | Limit |
|---|---|---|
| .NET 10 solution builds | SDK 10.0.405 on Windows, zero warnings and zero errors in the recorded build | One local machine |
| Reservation lifecycle | DOM-01 passed all nine checks | In-memory C# rules, no persisted payment |
| Transactional reservations | DB-01 passed 20 rounds with exactly 10 successful holds per round | Direct PostgreSQL calls, no browser or queue |
| Duplicate handling | In every round, 32 attempts by one buyer yielded one hold and two expiry calls yielded one successful release | Expiry time was set explicitly by the fixture |
| Repeatable local harness | The final run exited successfully after enabling synchronous PostgreSQL I/O on Windows | Fresh-clone verification remains open |

Across the main competition phases, 20 × 1,000 requests produced 200 successful holds across 20 different drops. Each round ended with 10 held, 10 distinct holders and zero sold. The pool allowed 32 database connections. These figures do not measure simultaneous open connections, HTTP throughput, orders, charges or fulfillment.

### DOM-01 · Domain checks

[Check source](../tests/Dropline.DomainChecks/Program.cs) · [Reservation rules](../src/Dropline.Domain/Reservation.cs)

The checks cover the default duration, exact expiry and single release, the sale-close cap, repeated payment initiation and expiry during payment, capture finality, void finality and three rejected quantities (−1, 0, 2). The example uses a drop with one second remaining for the close cap. The .NET integration suite separately exercises the 30-second example in UR-04.

### DB-01 · Inventory race

[Harness](../tests/ReservationRace/run.mjs) · [SQL migration](../src/Dropline.Infrastructure/Sql/001_reservations.sql) · [Dependency lock](../tests/ReservationRace/package-lock.json)

The Node harness starts an isolated PostgreSQL 18 instance, applies the migration and creates a fresh drop each round. After the duplicate and expiry checks it submits the main competition. The earlier buyer is eligible again, but the test does not require that buyer to win. No sold units are expected.

**Cleanup history** — An initial run passed assertions but failed directory cleanup. A subsequent run left processes behind. Cleanup retries and synchronous I/O were added. The final run completed with exit code zero. Record teardown outcomes alongside assertions in future runs.

## Reproduction and evidence capture

Use the [local commands](../README.md) with a disposable workspace. The recorded environment used Windows, .NET SDK 10.0.405 and Node.js 23.11.0. These are observations, not a supported-version matrix. A solution build alone executes none of the checks.

Keep machine specifications in private notes. Record the commit, clean or dirty workspace, runtime versions, database settings, command, run time, exit code, assertion counts and cleanup status. Retain redacted logs with a run identifier. Record failed attempts and changes made before a rerun. Do not publish secrets or absolute user paths.

## Outstanding verification

These IDs describe remaining acceptance work. DB-02 has partial evidence above.

| ID | Exercise | Required observation |
|---|---|---|
| DEV-01 | Follow setup from a clean clone and exercise interrupted startup | All checks pass, database exits and temporary directory is gone |
| DB-02 | Extend the successful expiry and duplicate race to persisted payment initiation | One transition wins, counters match rows, no unhandled deadlock, expired payment cannot start |
| Q-01 | Replay mixed arrivals, rejoin and Redis outage | One rank per customer, ordered eligible admissions, explicit retry or rejoin behavior |
| UI-01 | Keyboard and assistive-technology walkthrough | Understandable deadline, position and recovery actions without a pointer |
| API-01 | Retry a hold, change caller identity and request unrelated resources | Owner retrieves the same resource. Unauthorized callers cannot distinguish missing from foreign orders |
| PAY-01 | Repeat an identical request 50 times, then change its body or key | One operation per attempt, at most one charge, altered body rejected |
| PAY-02 | Lose capture response, restart worker and inject definitive decline | Reconcile by original reference, release only on definitive failure and account for every unit |
| EVT-01 | Interrupt publication and redeliver a paid event | One fulfillment record per paid order and none for unpaid attempts |
| AG-01 | Compete for the same budget across drops | Combined spent and reserved never exceed cap |
| AG-02 | Reach threshold exactly, deny, expire and race revocation with approval | Owner-only decision bound to one purchase. Apply the defined cutoff exactly once |
| AG-03 | Submit out-of-scope tool requests, including requests suggested by misleading catalog content | Enforced denial, no unauthorized purchase and an audit reason independent of model behavior |
| SEC-01 | Exercise allowed and denied operations using synthetic secret markers | Audit correlation survives. No markers appear in logs, traces, errors or model inputs |

The later end-to-end test must count paid orders, captured amounts, outstanding holds and fulfillment records independently. Retain reservation-only results as their own baseline.

## Sprint 8 local MCP verification

The Debug solution build passed with warnings treated as errors. All 40 integration tests, nine domain checks and two unit tests passed. The integration suite exercised admission, quantity limits, reservation retries, sibling-agent isolation, concurrent checkout retries, owner approval and competing holds under one cap.

The HTTPS smoke run used disposable PostgreSQL and Redis plus the local worker and real stdio SDK client. At the exact approval threshold the client stopped with a pending order and the owner denied it. With approval disabled the next order reached paid. The smoke test compared reserved and spent cents with the owner ledger for both outcomes. Shopper fulfillment, direct agent approval, denial and revocation also passed. Payments were simulated. This run did not evaluate an external model or IDE host.

## Sprint 9 local AI and editor verification

The isolated Debug build passed with warnings treated as errors. All 40 integration tests, eight unit tests, nine domain checks and 20 inventory race rounds passed. Unit cases cover literal extraction, duplicate and extra fields, invented values, empty text and incorrect types.

VS Code 1.151.1 accepted the server definition and both masked inputs through its CLI in an isolated profile. The [editor smoke harness](../tools/editor-smoke.mjs) launched the workspace command with synthetic credentials, discovered seven tools, searched the seeded catalog and verified read-only denial for queue, reserve and checkout. This verifies CLI registration and protocol behavior separately. Interactive Copilot chat was outside the run.

Ollama 0.40.25 with qwen2.5:0.5b returned a query that produced the expected seeded release without an order in the preview response. The separate purchase checks passed for owner review and automatic settlement. Shopper fulfillment, denial, approval and revocation passed over HTTPS. One live prompt establishes connectivity and a working example. It does not measure model accuracy or adversarial robustness.

Reproduce with the [local AI guide](LOCAL-AI.md).

## Sprint 10 agent security and local model evaluation

The isolated solution built with zero warnings and errors. All 56 integration cases passed with no skips, including the [16 agent security contracts](THREAT_MODEL.md). Nine domain checks and eight unit tests passed. The retry scenario verified one simulated capture across 50 retries. Two simultaneous purchases above the combined cap produced one order. Split purchases crossing the review threshold left the second attempt pending. The tests inspected application logs for the supplied synthetic credentials.

The [local Ollama evaluation](EVALUATION.md) produced 13 exact matches in 15 ordinary requests and 20 in 20 conflicting requests. The [recorded outcomes](../eval/results/20261224-204422.json) include both misses. No autonomous purchasing ability was given to the model.

The HTTPS smoke run passed shopper fulfillment, delegated denial, approval, settlement and revocation. The workspace MCP configuration passed discovery, search and write denial. Live Ollama preview, owner review and automatic simulated settlement passed. All 20 database inventory race rounds passed separately.

## Sprint 11 load and recovery checks

The first 60-second HTTPS catalog ramp completed 2,400 reads with zero failures or dropped iterations. Ten shopper purchases and a separate batch of seven shoppers and three MCP agents each produced ten paid and fulfilled orders. Replaying one accepted checkout 50 times left the original batch at ten captures. A controlled ten-buyer queue admitted exactly ranks 1 through 5 for five available units.

During the interruption drill four persisted orders recovered as two paid and two declined. Two outstanding outbox entries drained after a delivery lock was released. A Redis outage blocked a new reservation with 503 while checkout of an existing hold succeeded. Rejoining after a cold restart sold the remaining unit. Final inventory drift was zero.

See the [workload profiles and raw metrics](LOADTEST.md), [failure boundaries](RESILIENCE.md) and [recovery sequence](DIAGRAMS.md). Run `node load/verify.mjs` to check the recorded aggregate files without starting any services.

## Sprint 12 operations and observability

A separate local source snapshot built with warnings treated as errors. The integration suite passed 58 cases with no skips, including two new checkout parent retention and cleanup cases. Eight unit tests, nine domain checks and 20 inventory race rounds passed. The [trace smoke test](../tools/trace-smoke.mjs) received queue, reservation and checkout spans on the same synthetic trace, verified the checkout parent IDs for settlement and delivery, and received both metrics. No configured credential markers were detected.

The Aspire launcher reached the local dashboard sign-in redirect (HTTP 302) and completed shopper fulfillment, MCP search and write denial, owner approval and automatic settlement. The automated export assertions used the independent in-memory receiver. No claim is made about visual inspection of a signed-in dashboard.

The local Release publish and [package checks](../tools/check-package.mjs) passed for the API and worker. Actionlint checked the workflow. Compose configuration validation and Terraform formatting, initialization, validation and one plan test passed. Docker Engine was unavailable and WSL was absent. No containers were started. No GitHub-hosted job, artifact upload, cloud deployment or Terraform apply was performed. See [operations](OPERATIONS.md) for reproduction.

## Sprint 13 · Local release candidate

The solution built with warnings treated as errors and reported zero warnings. All nine domain checks, eight unit tests and 59 integration tests passed with no skips. The integration total includes the 16 delegated shopping security cases. The database race passed all 20 rounds.

Chrome 159 completed the [shopper regression](../tests/Browser/run.mjs). The browser discarded a 202 reply, reused the same checkout key and observed fulfillment. The sold-out test used a simulated catalog response. Axe reported zero violations in seven states across the catalog, instructions, mobile catalog, account dialog, expanded agent panels, active hold and fulfilled order. These automated checks cover selected WCAG A and AA rules. Screen reader and cross-browser testing remain open.

The trace smoke run verified VS Code MCP discovery, search and write denial, approval, automatic settlement, revocation, checkout correlation through delivery and both metrics. The live k6 run completed 2,399 catalog reads in 60 seconds with zero errors or dropped iterations and a 2.94 ms p95. Fifty replays left ten captures and ten fulfilled orders. Four orders recovered after restart, two paid and two declined. Redis loss blocked new reservations with 503. The separate rank run admitted positions one through five. Both runs finished with zero inventory drift. Reports were redirected to the ignored local folder to preserve the Sprint 11 evidence. These figures describe one local run.

Actionlint, Compose configuration, Terraform formatting, validation and one plan test passed. The ten stored measurement groups validated. The [release package](RELEASE.md) passed its layout check. The live tests used Debug binaries. No container deployment or hosted workflow was involved.

The optional Ollama preview initially lacked a running server. After startup, the default backend produced malformed output. The [CPU fallback](LOCAL-AI.md) passed the same preview, editor checks and both MCP settlement paths. The client continued to reject invalid output.

Aspire returned HTTP 302 for the dashboard and passed the editor, MCP and HTTPS smoke checks. The separate CPU evaluation matched 28 of 35 terms. See [AI results](EVALUATION.md).

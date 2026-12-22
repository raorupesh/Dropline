# Accomplishments and verification record

[Documentation](README.md) / Engineering evidence

**Reference revision** — b40ecd5, the first reservation implementation. Results below are from the earlier local development session. The documentation pass reviewed source and recorded outcomes without rerunning application tests. Raw console transcripts and a hardware profile are absent from the commit.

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

The checks cover the default duration, exact expiry and single release, the sale-close cap, repeated payment initiation and expiry during payment, capture finality, void finality and three rejected quantities (−1, 0, 2). The example uses a drop with one second remaining for the close cap. The separate 30-second example in UR-04 is still a specification.

### DB-01 · Inventory race

[Harness](../tests/ReservationRace/run.mjs) · [SQL migration](../src/Dropline.Infrastructure/Sql/001_reservations.sql) · [Dependency lock](../tests/ReservationRace/package-lock.json)

The Node harness starts an isolated PostgreSQL 18 instance, applies the migration and creates a fresh drop each round. After the duplicate and expiry checks it submits the main competition. The earlier buyer is eligible again, but the test does not require that buyer to win. No sold units are expected.

**Cleanup history** — An initial run passed assertions but failed directory cleanup. A subsequent run left processes behind. Cleanup retries and synchronous I/O were added. The final run completed with exit code zero. Record teardown outcomes alongside assertions in future runs.

## Reproduction and evidence capture

Use the [local commands](../README.md) with a disposable workspace. The recorded environment used Windows, .NET SDK 10.0.405 and Node.js 23.11.0. These are observations, not a supported-version matrix. The checks use a console application and a Node script. A solution build alone executes neither check.

Record the commit, clean or dirty workspace, OS and hardware, runtime versions, database settings, command, run time, exit code, assertion counts and cleanup status. Retain redacted logs with a run identifier. Record failed attempts and changes made before a rerun. Do not publish secrets or absolute user paths.

## Outstanding verification

All checks in this table are planned. IDs describe acceptance work and do not imply test files exist.

| ID | Exercise | Required observation |
|---|---|---|
| DEV-01 | Follow setup from a clean clone | Both checks pass, database exits and temporary directory is gone |
| DB-02 | Compare domain and database boundaries, race expiry, a duplicate reservation and checkout | One transition wins, counters match rows, no unhandled deadlock, expired payment cannot start |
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

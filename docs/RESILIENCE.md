# Sprint 11 · Local recovery drills

The [launcher](../load/run.mjs) manages disposable children. It stops only processes it created. The database and local worker simulate payment and delivery. The [recorded results](../load/results/2026-12-25T00-02-27-262Z.json) cover controlled interruptions, with counts checked directly against PostgreSQL.

## Recovery after API and worker interruption

1. Four shoppers obtained holds. The worker stopped before they checked out. Two requests selected simulated success and two selected simulated decline.
2. The launcher stopped the API after the four checkout responses. All four orders remained in processing. It waited three seconds before restarting the API. This measures delayed worker processing after durable acceptance. It does not measure third-party network latency or circuit-breaker behavior.
3. A test transaction blocked the local delivery table while the worker restarted. The two successful settlements produced two unsent outbox entries. The other two orders declined.
4. Releasing the lock allowed both deliveries. The harness observed complete reconciliation after 532 ms, including polling time. Final counts were two sales, two captures, two fulfillments, two declines, zero held units and zero unfinished reservations.

## Redis interruption

The launcher prepared a held unit and a second admitted customer, then stopped its private Redis process. The second customer's new reservation returned HTTP 503. Checkout for the already held unit still produced one paid, captured and fulfilled order. The launcher restarted its API and worker against a fresh, empty Redis instance. The second customer rejoined and bought the remaining unit. The final inventory drift view returned zero rows.

Redis recovery here requires a new queue entry. The run did not test preservation of queue rank, automatic replica promotion or a live connection switching clusters. The PostgreSQL handoff represents the current delivery architecture. There was no Kafka broker. No production services or real payment instruments were involved.

## What would fail this run

The harness stops on unexpected HTTP outcomes, duplicated or missing orders, disagreement between paid, sold, captured and fulfilled counts, remaining held or paying reservations, or inventory drift. A missing expected backlog or failure to drain before the timeout also fails the run. See [load test instructions](LOADTEST.md) and the [recovery sequence](DIAGRAMS.md).

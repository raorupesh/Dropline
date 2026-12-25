# Sprint 11 · Local load measurements

## Scope

The question was whether local shopping and delegated checkout remain consistent under concurrent use. Catalog throughput and completed purchases use different workloads. The catalog run issued 2,400 reads in 60 seconds. The transaction runs used ten distinct synthetic customers. No run simulated 1,000 concurrent shoppers.

Measured on Windows x64 using an Intel Core i5-10210U, eight logical processors, 7.83 GiB RAM, .NET 10 Debug binaries and k6 OSS 2.4.0. The database, Redis, API, worker and clients shared one machine. About 1.3 GiB was free at the initial check. To limit memory pressure the catalog ramp capped k6 at 20 virtual users. No external commerce service, cloud runner or model inference was used.

## HTTPS measurements

| Workload | Requests | Mean req/s | Median ms | p95 ms | p99 ms | Maximum ms | HTTP failures | Dropped iterations |
|---|---:|---:|---:|---:|---:|---:|---:|---:|
| Baseline | 26 | 5.20 | 2.30 | 10.68 | 77.72 | 99.34 | 0 | 0 |
| Catalog ramp | 2,400 | 40.00 | 1.97 | 6.81 | 29.61 | 612.75 | 0 | 0 |
| Same checkout replay | 50 | 199.12 | 20.61 | 64.45 | 73.52 | 78.53 | 0 | 0 |

The [catalog metrics](../load/results/2026-12-25T00-00-15-355Z.json) cover a five-second 5 req/s warm-up and a separate ramp from 10 to 50 req/s over 30 seconds, followed by 30 seconds targeting 50 req/s. Each read checked for the seeded TIDE-02 product. The 612.75 ms maximum warrants repeated runs before setting latency objectives. k6 HTTP duration excludes connection setup. Percentiles describe one run per workload.

The [replay metrics and transaction counts](../load/results/2026-12-25T00-02-27-262Z.json) include 50 requests from ten virtual users in a short burst. All used the same authenticated request, CSRF token, reservation and idempotency key after settlement. Every reply returned the original order ID with HTTP 202. The burst rate does not estimate new order throughput.

## Purchase outcomes

| Run | Shoppers | Agents | Stock | Paid | Captures | Fulfilled | Elapsed |
|---|---:|---:|---:|---:|---:|---:|---:|
| Shopper checkout | 10 | 0 | 10 | 10 | 10 | 10 | 4.174 s |
| After 50 retries | 10 | 0 | 10 | 10 | 10 | 10 | Same orders |
| Mixed checkout | 7 | 3 | 10 | 10 | 10 | 10 | 11.650 s |

The Node harness measured each batch from client launch to database reconciliation. The mixed run includes three console clients, their local stdio MCP processes and polling. Each agent spent exactly its 5,000-cent allowance with zero remaining reservations against that budget. There were no extra orders, duplicate captures, duplicate fulfillments or unsold holds. The two batch times include different startup work and do not establish the overhead of MCP alone.

## Combined repeat run

The [repeat report](../load/results/2026-12-25T00-05-42-075Z.json) records a fresh cluster and the complete default command. It used the same hardware and traffic profiles. The table above shows the first runs.

| Workload | Requests | Mean req/s | Median ms | p95 ms | p99 ms | Maximum ms | HTTP failures | Dropped iterations |
|---|---:|---:|---:|---:|---:|---:|---:|---:|
| Baseline | 25 | 5.00 | 2.47 | 14.71 | 61.13 | 75.05 | 0 | 0 |
| Catalog ramp | 2,399 | 39.98 | 2.63 | 4.52 | 5.38 | 87.26 | 0 | 0 |
| Same checkout replay | 50 | 319.75 | 9.27 | 49.20 | 50.26 | 50.39 | 0 | 0 |

The shopper batch settled in 3.591 seconds and the mixed batch in 7.644 seconds. Both again produced ten captures and ten fulfillments. Replays left the counts unchanged. Recovery again drained two outstanding events, this time in 519 ms. Both runs finished with zero inventory drift. The [latency chart](DIAGRAMS.md) shows substantial variation in the upper percentiles. These two runs do not establish a maximum sustainable rate.

Use `node load/verify.mjs` for an offline consistency check of the saved summaries and transaction counts.

## Queue order with scarce inventory

In the [rank check](../load/results/2026-12-25T00-04-31-472Z.json), ten buyers joined a five-unit sale with admissions paused. The harness used the shopper API and the delegated endpoints behind MCP. Agents held ranks 2, 5 and 9. After the worker restarted, exactly the first five ranks were admitted. The remaining buyers had queue positions 1 through 5. Three shoppers and two agents paid. All five purchases were captured and fulfilled. No inventory mismatch remained.

This controlled ordering checks a particular arrival sequence. It cannot establish statistical fairness across repeated random arrivals. The mixed batch above separately exercised the actual MCP transport.

## Reproduce

Follow the [Debug build, Redis, npm and certificate setup](../README.md). Use the free [k6 OSS CLI](https://grafana.com/docs/k6/latest/set-up/install-k6/) on PATH or provide its executable via `K6_BIN`. On Windows the package ID is `GrafanaLabs.k6`. Keep TLS verification enabled and configure Node to trust the public development certificate. Leave port 7196 free. Run from the repository root.

```powershell
node load/run.mjs
node load/run.mjs --rank-only
```

The first command runs the baseline, ramp, shopper and mixed batches, retries and [failure drills](RESILIENCE.md). To repeat only transactions and failures, use `node load/run.mjs --flows-only`. The second command uses a separate cluster for a controlled queue check. The recorded catalog and transaction measurements came from separate launches. The [k6 script](../load/traffic.js) is invoked by the [launcher](../load/run.mjs). Do not use real credentials. Only the launcher creates the temporary authenticated retry context.

The launcher uses disposable loopback services and prepares accounts in two batches of five, restarting its own API between batches to keep the registration limit intact. Registration and login are excluded from timings. Each successful run writes a timestamped JSON file under `load/results/` with aggregate metrics. Report hardware and software versions with the results. Never publish process environments, session cookies or raw debug logs.

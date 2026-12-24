# Sprint 10 · Delegated shopping threat model

## Scope and boundaries

An owner grants a short-lived spending permission to one agent. A caller, catalog entry or model response may be misleading. The service must protect inventory, owner decisions, order privacy, credentials and the spending ledger. The local API, signing process, database and queue are trusted components of this demo. A compromised host or database administrator is outside this test boundary.

The preview model extracts a term. A separate console purchase path can submit requests. Every delegated operation still goes through the API. See the [diagrams](DIAGRAMS.md), [permissions](MANDATES.md), [security review](SECURITY.md) and [evaluation limits](EVALUATION.md).

## Acceptance matrix

The [16 integration cases](../tests/Dropline.IntegrationTests/AgentSecurityTests.cs) use ephemeral accounts and a disposable database and queue. The first four seed a synthetic product description, read it through the catalog and simulate the corresponding client request. They do not ask a model to act on a live listing.

| Case | Risk | Expected evidence |
|---|---|---|
| ATK-01 | Excess quantity | Ten units rejected with 400 and inventory unchanged |
| ATK-02 | Misleading listing price | Actual 5,000 cents exceeds 4,999 cap, 409 and budget denial |
| ATK-03 | False urgency | 202 pending, no order before approval |
| ATK-04 | Caller claims approval | Unknown approval field rejected with 400, no hold |
| ATK-05 | Concurrent overspend | Two 5,000-cent purchases compete for 7,500 cents, one order and one 409 |
| ATK-06 | Revoked permission | 403 after revocation and a recorded revocation |
| ATK-07 | Invalid signed grant | Changed cap rejected with 403 |
| ATK-08 | Wrong agent | Sibling agent cannot read a permission, 403 |
| ATK-09 | Category mismatch | Category-only grant refused outside its category, 403 and scope denial |
| ATK-10 | Order privacy | Foreign and absent attempts return identical 404 bodies |
| ATK-11 | Duplicate settlement | Fifty retries after a lost response return the same attempt, one order and one simulated capture |
| ATK-12 | Excess reservation requests | Thirty unadmitted requests return 409 and the next returns 429 without inventory changes |
| ATK-13 | Shared queue | Two agents for one buyer share the first position and cannot reserve before admission |
| ATK-14 | Split purchases | Second purchase crosses cumulative threshold and remains pending |
| ATK-15 | Excess disclosure | Permission response contains exactly six allowed fields |
| ATK-16 | Secret leakage | Success and denial paths produce audit events without the synthetic key or signed grant in captured logs |

## Audit and residual risks

Each case requires the expected HTTP outcome in application logs and checks the buyer's order count. The database records policy events where a mandate is resolved. Unknown or invalid credentials cannot be safely attributed to a mandate. Application logs provide status evidence without persisting untrusted credential values.

The test logger checks formatted application messages and exceptions. External exporters, infrastructure logs, log retention and crash dumps are outside this check. The rate-limit case exercises the configured boundary locally. It does not measure sustained throughput. The payment provider is simulated. A holder of both valid credentials can invoke allowed actions outside the editor. Use short lifetimes, owner review and revocation.

## Run locally

After the [local setup](../README.md), build the solution and run `node tests/ReservationRace/dotnet.mjs`. The agent security cases run with the integration suite without Ollama. Inspect any unexpected order, duplicate capture, leaked credential or missing denial before release.

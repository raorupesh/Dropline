# Dropline: engineering guide

## Business requirements

A shopper needs a fair chance to reserve limited inventory and a safe way to retry checkout after a lost reply.

**Required outcome**: Enforce the reservation owner and spending limit, and settle a simulated purchase only once.

**Acceptance scenario**: Reserve an item, complete a simulated checkout and retry the same operation. Compare the order identifier, settlement count and remaining inventory.

## Architecture

```mermaid
flowchart LR
    A["Shopper or delegate"] ==> B["ASP.NET API"] ==> C["PostgreSQL ledger"] ==> D["Fulfillment worker"]
```

**Implementation and design references**: [docs/BRD.md](docs/BRD.md) · [docs/ARCHITECTURE.md](docs/ARCHITECTURE.md) · [docs/SDLC.md](docs/SDLC.md) · [docs/RESILIENCE.md](docs/RESILIENCE.md)

**Design tradeoff**: Redis assists coordination. Recovery must reconcile inventory with durable state before admitting new orders.

## Software development lifecycle

This is a proposed change and release process. The checks below are acceptance criteria, not a historical test report.

1. **Plan**: Record the affected user journey and a reproducible example of the current behavior. Use the acceptance scenario above as the starting point.
2. **Design**: Identify the boundary that changes in the diagram. Describe the input, expected result and failure behavior before changing the implementation.
3. **Build**: Keep the change and its fixture together. Update the linked reference if the observable behavior changes.
4. **Verify**: Run the disposable local smoke scenario and the recovery drills. Record settlement counts and worker health before release.
5. **Release and maintain**: Record the revision, environment and observed results. Recheck the acceptance scenario after publication. If it regresses, restore the last verified revision and attach the failing example to the follow-up issue.

## Future enhancements

These proposals are outside the current release commitment.

* **Next**: Expose a shopper receipt that links retries to the original order without showing credentials.
* **Later**: Add a controlled release simulator that compares queue times with different admission policies.

## Reuse

The [MIT license](LICENSE) covers original contributions by Rupeshwar Rao. Other contributors retain their rights. Third-party code, course materials, datasets, media and dependencies remain subject to their respective terms.

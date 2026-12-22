# Software development life cycle

[Documentation](README.md) / Delivery process

**Status** — Proposed working agreement for changes after baseline b40ecd5. The steps are manual until automation is demonstrated. The current documentation review does not authorize implementation or release.

## How a change moves through review

```mermaid
flowchart LR
  Need[Business need] --> Story[Story and examples]
  Story --> Design[Design and threat review]
  Design --> Ready{Ready to build?}
  Ready -->|No| Story
  Ready -->|Yes| Build[Implement and test]
  Build --> Verify{Evidence sufficient?}
  Verify -->|No| Build
  Verify -->|Yes| Review[Review and release decision]
  Review --> Observe[Monitor and reconcile]
  Observe -->|Incident or feedback| Need
```

| Stage | Accountable role | Work and exit evidence |
|---|---|---|
| Discover | Product | Record affected buyer, business impact, exclusions and success measure in the [BRD](BRD.md). Assign a BR identifier |
| Specify | Product and QA | Write a [user requirement](REQUIREMENTS.md) with a positive case, rejection, boundary and retry. Name the test and resolve policy questions that affect its outcome |
| Design | Engineering | Update [architecture](ARCHITECTURE.md) and [diagrams](DIAGRAMS.md). Record transaction boundaries, alternatives, migration compatibility and recovery plan |
| Review risk | Security | Identify new data, actors and permissions. Link [threats](SECURITY.md) to negative checks. Assign owners to unresolved risks |
| Implement | Engineering | After approval to build, make a small reviewable change. Keep unrelated cleanup separate. Include reproducible setup and tests |
| Verify | QA | Compare actual results against acceptance criteria. Record revision, environment, commands, failures, retries and limitations in [evidence](EVIDENCE.md) |
| Release | Maintainer | Inspect the exact diff and staged files. Record reviewer, scope, residual risk, rollback trigger and decision. Tag only a verified revision when release is authorized |
| Operate | Operations | Reconcile state, review alerts and record incidents. Feed missed scenarios back into requirements and regression tests |

One contributor may perform several roles. Record self-review explicitly. Never infer independent approval from a passing check.

## Definition of ready

- [ ] The business goal and user story link to each other. Out-of-scope work is named.
- [ ] Actors, preconditions, input ownership, failure outcomes and time boundaries are clear.
- [ ] A reviewer can determine pass or fail from the proposed test. Blocking decisions have an owner and resolution.
- [ ] The design identifies data retention, privilege changes and dependency costs. Local operation remains free.
- [ ] The owner has approved moving from design to implementation.

**Example** — UR-04 covers expiry at the exact deadline. The design review must specify which clock decides, which row is locked and what a losing checkout returns. A passing domain check alone cannot close DB-02.

## Definition of done and review checklist

- [ ] Link BR, UR, threat and evidence IDs in the change description. Update affected diagrams and decisions in the same review.
- [ ] For code changes, build and run affected checks. For database changes, verify fresh install, upgrade, concurrent writers and recovery using disposable data.
- [ ] Exercise invalid inputs and dependency failures. Check ownership, redaction and retry safety wherever relevant.
- [ ] Explain failing, flaky or skipped checks. Do not count a retry as an uninterrupted pass.
- [ ] Inspect the staged diff for private paths, credentials, generated files, test data and unexpected dependencies.
- [ ] Document residual risks, rollback steps and the reviewer's decision. Keep unfinished requirements partial.
- [ ] For documentation-only changes, check links, diagrams, terminology and consistency with the named source revision. Record that runtime checks were outside scope.

## Release decisions

| Candidate | Minimum evidence | Stop conditions |
|---|---|---|
| Local reservation demonstration | DOM-01 and DB-01 with clean exit, documented environment and clear limitations | Broken setup, stale database or incorrect inventory |
| Core checkout | DEV-01, DB-02, Q-01, UI-01, API-01, PAY-01/02, EVT-01 and SEC-01 plus a paid-order reconciliation run | Unauthorized access, counter drift, duplicate charge, untracked pending payment or missing recovery path |
| Agent checkout | Core evidence plus AG-01/02/03, approval and revocation review, deterministic denial tests and separate model evaluation results | Unauthorized action, leaked credential, bypassed approval or budget breach |

No milestone currently authorizes a public deployment. A successful local demonstration is insufficient evidence for a release of the service.

## Migration and incident procedure

1. Document the old and new data shapes. Prefer adding compatible structures, migrating data, verifying totals and only then retiring the old structures. Rehearse recovery on a disposable copy.
2. If a release changes inventory or money incorrectly, pause affected writes. Preserve operation IDs, timestamps and redacted evidence. Assign an incident owner and record the affected window.
3. Compare inventory and attempts, payment provider outcomes and local order records. Keep ambiguous payments reserved. Never replay a capture solely because the original reply was lost.
4. Return to a compatible application version only after checking schema compatibility. When reverting could discard accepted orders, use a reviewed corrective migration and reconcile again.
5. Resume after a named reviewer verifies the invariants. Record impact, timeline, contributing factors, remediation owner and regression coverage. Update the risk register.

## Reusable change record

| Field | Fill in for each change |
|---|---|
| Scope | Short title, baseline revision, affected IDs and exclusions |
| Decision | Chosen option, alternatives, reason and consequence |
| Risk | Data touched, trust boundaries, failure modes and residual risks |
| Evidence | Environment, command or review method, expected and actual result, artifact location |
| Recovery | Trigger, containment, rollback or corrective action, validation |
| Disposition | Author, reviewer, date, approved scope and open items |

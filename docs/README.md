# Dropline documentation

**Sprint 13 · Local release candidate**

Start with the [release checklist and browser tests](RELEASE.md). See [local Aspire, tracing and CI](OPERATIONS.md).

Start with [load measurements and reproduction steps](LOADTEST.md), [failure recovery](RESILIENCE.md) and the [benchmark diagrams](DIAGRAMS.md).

Review the [agent threat model](THREAT_MODEL.md), [Ollama evaluation results](EVALUATION.md) and [security workflows](DIAGRAMS.md).

See [local MCP tools](MCP.md) and [Ollama, VS Code and the preview workflow](LOCAL-AI.md).

Dropline is a flash-sale checkout project for people and delegated shopping agents. The current service handles customer accounts and [flash sales](FLASH-SALES.md). See [checkout decisions and workflows](CHECKOUT.md) and the [seven Sprint 3 diagrams](FLASH-DIAGRAMS.md). See [local setup](../README.md), [identity endpoints and decisions](IDENTITY.md) and the [architecture records](ARCHITECTURE.md).

Try the [browser storefront and shopper workflow](STOREFRONT.md) and [agent registration](AGENT-IDENTITY.md) with [signed spending permissions](MANDATES.md).

| Question | Start here |
|---|---|
| Who benefits, and how will we measure success? | [Business requirements document](BRD.md) |
| What must a shopper, agent or operator be able to do? | [User requirements and acceptance criteria](REQUIREMENTS.md) |
| What exists, and what will connect later? | [Architecture decisions](ARCHITECTURE.md) and [system and workflow diagrams](DIAGRAMS.md) |
| Which failures could cost money, inventory or privacy? | [Security and threat model](SECURITY.md) |
| How do changes move from proposal to release? | [Software development life cycle](SDLC.md) |
| What has been demonstrated? | [Accomplishments and verification record](EVIDENCE.md) |

## How to read status

**Observed** means a named check passed in a recorded run. **Partial** means only some paths or layers exist. **Planned** means the behavior is a requirement awaiting implementation. **Open** marks a decision or risk that still needs review. A diagram alone never changes status.

Follow a business goal through its identifiers. For example, BR-01 leads to UR-02, threat T-01 and the DB-01 test. Keep those identifiers stable as requirements change.

The repository maintainer coordinates updates. Product, engineering, security and release are review responsibilities and may be held by one person. No independent approval is implied. Use the [change checklist](SDLC.md) for every feature, migration and change to a trust boundary.

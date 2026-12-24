# Sprint 7 · Agent identity

[Architecture](ARCHITECTURE.md) · [Customer sessions](IDENTITY.md)

## ADR-025 · Separate customer and agent credentials

A signed-in owner registers an agent through My agents. Generate 32 random bytes, return a bearer key once and store its SHA-256 digest. The key authenticates a machine to a read-only identity endpoint. On its own it confers no reservation, order, payment or account authority. Losing a key requires revocation and replacement. Use synthetic local identities only.

Owner management requires HTTPS, a session and antiforgery on writes. Agent identity requires a bearer key even when a session exists. Revocation blocks subsequent checks. Already authorized requests can finish. Audit records contain agent ID, action and server time. Unknown keys cannot be associated with an owner. Keep headers and registration responses out of logs.

## ADR-026 · Registration and revocation

Serialize registration per owner to enforce a local limit of five active agents. Revocation clears the digest. Foreign and missing IDs return 404. After a lost creation response, check the list and revoke the inaccessible entry before replacing it.

```mermaid
sequenceDiagram
    participant O as Owner
    participant A as HTTPS API
    participant D as PostgreSQL
    participant B as Agent client
    O->>A: Register with session and CSRF token
    A->>D: Store digest and registration event
    A-->>O: Show key once
    O->>B: Configure client privately
    B->>A: Request identity with bearer key
    A->>D: Check digest, owner and active state
    A-->>B: Agent identity and read-only scope
    O->>A: Revoke agent
    A->>D: Clear digest and record revocation
    B->>A: Retry identity check
    A-->>B: 401
```

## HTTP contract

| Route under /api/v1 | Result |
|---|---|
| POST /me/agents | Send only a name of 1 to 60 characters. Returns 201 with id and key, or 409 at the limit |
| GET /me/agents | Owner's registrations with creation, last use and revocation times |
| DELETE /me/agents/{id} | Revoke an owned agent and return 204 |
| GET /agent/me | Send Authorization with the Bearer scheme. Returns id, name and scope or 401 |

See [signed mandates and approvals](MANDATES.md) for additional spending authority. The [local MCP server](MCP.md) uses a single credential pair. Do not put keys into prompts or URLs.

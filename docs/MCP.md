# Sprint 8 · Local shopping tools

[Permissions](MANDATES.md) · [Queue](FLASH-SALES.md)

## ADR-029 · One local process per credential pair

Use the official [C# MCP SDK](https://csharp.sdk.modelcontextprotocol.io/concepts/getting-started.html) over standard input and output. The MCP process calls only Dropline on loopback HTTPS. Disable redirects and cookies. Supply a synthetic agent key and signed permission through the process environment. Never accept credentials, a URL, an owner ID or payment instructions from a tool call. Do not send credentials to model context, logs or stdout. Standard output is reserved for MCP frames.

## ADR-030 · Explicit reservation before payment

A queue call never initiates payment. A one-unit agent hold goes through the same customer queue and reservation primitive as the storefront. Bind the hold to the signed permission in PostgreSQL. Checkout locks and checks the active agent, mandate, stock and current ledger before it consumes the hold. Use the hold ID as a stable operation identifier across retries. A sibling agent cannot use or read it. Ordinary hold expiry applies before checkout. Approval does not extend the hold.

## ADR-031 · Reproducible reference shopper

Use a deterministic console client to exercise discovery and tool calls. Treat catalog descriptions as untrusted text. Filter and sort by structured category, cents and availability. Require an explicit purchase option to spend simulated funds. The client must stop at owner review. External model planning and remote transports are separate follow-up work.

```mermaid
sequenceDiagram
    participant C as Reference client
    participant M as Local MCP server
    participant A as Dropline API
    participant D as Redis and PostgreSQL
    C->>M: Discover tools and search products
    M->>A: Read catalog and permission
    C->>M: Join queue
    M->>A: Authenticate and check signed scope
    A->>D: Shared customer position
    C->>M: Reserve one item after admission
    M->>A: Request a bound hold
    C->>M: Checkout hold
    A->>D: Serialize budget and record decision
    alt Approval required
        A-->>C: Pending through MCP
    else Within automatic allowance
        C->>M: Read purchase state
        M-->>C: Payment status
    end
```

## Run locally

Build the solution in Debug and start the [local demo](../README.md). Create an agent and a matching signed mandate in the same running demo. Supply `DROPLINE_AGENT_KEY` and `DROPLINE_MANDATE` through a private process environment. Keep both out of shell history, prompts, repository files and shared IDE settings. Use only a trusted local client. A process with both values can spend the permitted demo budget.

```sh
dotnet run --project src/Dropline.Agent --no-build -- RIDGE-01 12000
dotnet run --project src/Dropline.Agent --no-build -- RIDGE-01 12000 --buy
```

The first command previews a matching release. The second can spend up to 12,000 USD cents in the simulator. The client exits after 90 seconds or at owner review. A timeout can leave a live hold or payment. Check owner activity before starting another run.

| Tool | Inputs | Result |
|---|---|---|
| list_my_mandates | None | Configured mandate only, including remaining cents |
| search_products | query, category | Up to 50 public catalog matches by ascending price |
| get_drop_status | drop_id | Sale window and estimated stock |
| join_queue | drop_id | Shared position or admission |
| reserve_item | drop_id, qty of 1, request_id | Hold ID, price and deadline. Reuse the same request UUID on retry |
| checkout | hold_id | One delegated attempt per hold |
| get_order | order_id | Current status using the delegated attempt ID |

Migration 009 binds each hold to a mandate. A hold locks inventory. Budget is checked again at checkout because other orders may have consumed it. Only the authenticated owner can approve or deny a pending purchase. The deterministic client requires no model download, cloud account or paid API.

Since Sprint 9 the server defaults to read-only. All seven tools remain discoverable. Only the explicit purchase client launches the server with `--allow-purchase`. See [local AI previews and VS Code](LOCAL-AI.md) for setup and limits.

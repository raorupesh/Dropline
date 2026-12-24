# Sprint 7 · Delegated demo purchases

[Agent identity](AGENT-IDENTITY.md) · [Payment recovery](CHECKOUT.md)

## ADR-027 · Signed permission

The signed-in owner sets a USD cap in cents, an optional cumulative approval threshold, an exact category, an optional exact SKU and a lifetime of 1 to 60 minutes. One purchase is one unit. Return a compact ES256 JWS once. The API uses the .NET P-256 implementation and a process-local signing key for this disposable demo. Restart invalidates outstanding signatures. Persistent or multi-instance use requires a shared managed signing key and rotation policy. Never include keys or signed permissions in URLs, logs or prompts.

Require both the agent bearer key and the signed permission. Bind issuer, audience, owner, agent, mandate ID and expiry. The database stores a digest of the issued token and the same immutable policy. Recheck active credentials and policy under lock before allocation. The server chooses the price and simulated success method. The API accepts no payment details.

## ADR-028 · Atomic budget and D-02

Serialize allocation on the mandate. Sum the attempt ledger under lock. Pending approvals and processing orders reserve budget, paid orders spend it, and released or declined attempts count zero. This avoids a second balance that could disagree with payment recovery. Reaching the cumulative threshold requires the owner to confirm that specific item. A threshold of zero disables approval. A cap is per mandate.

Use the owner's Redis queue identity. A delegated purchase reserves stock and budget together. The existing paying state protects that unit against ordinary hold expiry and customer checkout. A pending attempt has no payment order. Approval creates the order, starting the existing recovery workflow. No extension is granted. The earlier of the original hold deadline and mandate expiry wins. Rejection, revocation and expiry release stock once. Revocation after payment initiation cannot undo settlement.

```mermaid
flowchart TD
    A[Bearer key and signed mandate] --> B[Shared customer queue]
    B --> C[Check admission and lock policy]
    C --> D{Within scope and budget?}
    D -->|No| E[Reject]
    D -->|Yes| F[Reserve one unit and budget]
    F --> G{Threshold reached?}
    G -->|Yes| H[Owner review]
    H -->|Expired, revoked or denied| I[Release]
    H -->|Approved| J[Payment processing]
    G -->|No| J
    J --> K[Paid and queued for fulfillment]
    J --> L[Declined and released]
```

## Running the local demo

Run `node tools/dev.mjs --smoke` after the [local build](../README.md) to exercise the owner and a cookie-free agent client. To explore manually, run `node tools/dev.mjs`, sign in, register under **My agents**, and open **Spending permissions and approvals**. A permission alone does not start a purchase. An agent client must submit the request. Use **Refresh approvals** to check for requests. Confirm the agent, SKU, amount and attempt before deciding. Balances update on refresh.

For the seeded Ridge Runner, use category `footwear`, SKU `RIDGE-01`, cap 15000 and threshold 12000. Its USD 120 price reaches the threshold. Denying returns the reserved amount to zero. An approved purchase moves the amount from reserved to spent once the worker records payment. A new permission creates an independent budget, even for the same agent.

## API under /api/v1

| Method and path | Authentication and result |
|---|---|
| POST /me/agents/{agent}/mandates | Owner session and CSRF. Submit category, optional sku, capCents, thresholdCents and minutes. A 201 response includes the signed mandate once |
| GET /me/mandates | Owner session. Returns policy details, reserved and spent cents, and attempts without credentials |
| POST /agent/purchases | Agent bearer key and nonzero UUID Idempotency-Key. The JSON body contains only mandate and dropId |
| POST /me/mandates/reviews/{attempt} | Owner session and CSRF. Submit an explicit boolean approve. A conflicting or expired decision returns 409 |
| DELETE /me/mandates/{id} | Owner session and CSRF. Revocation releases pending requests and returns 204 |

The threshold is required. Use 1 to require approval for every positive purchase. The maximum cap is 100,000,000 cents. SKU and category matching are exact. The signed payload is readable and must be kept private. The signing key is process-local. A restart does not undo accepted payments.

Repeat the purchase request with the same mandate, drop and key while waiting. A 202 response with `state: waiting` indicates a queue position. Once allocated, the response contains an attempt ID and a status of pending or processing. A retry returns current state while permission remains valid. Terminal results include paid, declined, denied and expired. After allocation, changing the drop under the same mandate and request key returns 422. Missing agent authentication returns 401, invalid scope or credentials return 403, and exhausted budget or unavailable stock returns 409. Back off on 429 or 503. After revocation use the owner view to inspect settlement.

## Operational limits

Pending units use the protected paying reservation state until a decision is recorded. The worker releases overdue reviews in batches of 50 per second. The deadline is enforced during approval even when the worker is offline. The ledger derives balances from immutable reservation amounts and current order status. The audit table records issuance, scope and budget refusals, pending and resolved attempts, and revocation. Requests rejected before policy resolution have no mandate audit entry. The [local MCP transport](MCP.md) also supports separate reservation and checkout. A durable key store and external payments remain future work.

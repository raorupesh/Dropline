# Shopper storefront

[Local setup](../README.md) · [Waiting room](FLASH-SALES.md) · [Checkout](CHECKOUT.md)

After building, run `node tools/dev.mjs` and open [the local store](https://localhost:7186/) with a trusted ASP.NET development certificate. The demo uses synthetic customers, simulated payment and local fulfillment records. Use a test address and a unique demo password of at least 15 characters.

The seeded releases end after approximately 17 and 30 minutes. If the catalog says “No releases scheduled”, restart the local launcher to reset the disposable database and create fresh demo releases. This clears local demo accounts, sessions and orders.

1. Create a demo account. Sign-in follows registration.
2. Join the queue on the live release. The upcoming release accepts early joins within five minutes of opening.
3. Wait for admission, then reserve one pair. Check the amount and local deadline. Cancel to release stock or select **Simulate checkout**.
4. Leave the page open until the worker reports fulfillment. After a lost reply, retry on the same page so the original request key is reused.

## ADR-024 · Same-origin browser client

Serve six embedded assets over HTTPS from the existing API. This avoids a second development server, cross-origin session configuration and additional frontend packages. Asset changes require a rebuild. The current implementation uses browser APIs directly. Reconsider the proposed React client when navigation and shared component state grow.

The browser uses textContent for catalog fields, session cookies for identity and a fresh antiforgery token for writes. Admission credentials and retry keys stay in memory. Reloading loses those keys. The page restores active holds and payment state from the owner-only reservation endpoint. It cannot recover a fulfillment receipt from a fresh page. No payment details are collected.

```mermaid
flowchart TD
    Catalog --> Login[Sign in or create demo account]
    Login --> Join[Join waiting room]
    Join --> Stream[Live position]
    Stream -->|Disconnected| Reconnect[Reconnect and check position]
    Reconnect --> Stream
    Stream -->|Lost position| Join
    Stream --> Admit[Admission deadline]
    Admit --> Hold[Reserve one pair]
    Hold --> Cancel[Release hold]
    Hold --> Checkout[Simulate payment]
    Checkout -->|Lost response| Retry[Reuse checkout key]
    Retry --> Checkout
    Checkout --> Status[Poll private order]
    Status --> Fulfilled[Demo fulfillment]
```

## Keyboard and live updates

Use Tab to reach a release and Enter to open shopper access. Focus starts on Email. Escape closes the dialog and returns to the initiating button. Each release has a named article and product-specific action labels. During admission, focus follows replaced controls only if the shopper stayed on that action or status. Cancellation returns to the same release without reloading. Admission closes and clears the event stream so a second join can subscribe again. To regression-test this, cancel with Tab and Enter, confirm focus lands on Join queue, then press Enter without refreshing and wait for a second admission.

The countdown uses a timer role. Numeric queue positions stay outside the live status region. Waiting, admission, hold, processing and fulfillment messages use a polite status region. Repeated polls with unchanged payment status do not rewrite it.

## Verification

The [asset tests](../tests/Dropline.IntegrationTests/StorefrontTests.cs) check HTTPS, content types and framing policy. For manual accessibility review, navigate by keyboard, close the account dialog with Escape, check focus at narrow widths and verify queue changes are announced without the countdown being read every second. The two demo releases use the same original shoe illustration with different color treatments.

## Keyboard and recovery checks

Press Tab and Enter to skip to releases. Open **How it works**, then press Escape to return focus to its button. Ridge Runner and Tide Low have different silhouettes and text labels. A sold-out release has no purchase action. If checkout loses its response, check the timer and retry in the same tab. The [browser suite](RELEASE.md) exercises this sequence with synthetic data.

# Sprint 9 · Local AI previews and VS Code

The console can ask a local model to extract a product name. VS Code can inspect the catalog using the same MCP server. These are independent entry points. Neither requires a paid service for the checks below.

## Try a disposable checkout

Complete the [local build and HTTPS setup](../README.md). Close any demo using port 7186 before starting another launcher. Keep certificate validation enabled. If Node needs a separate trust anchor, point `NODE_EXTRA_CA_CERTS` at the public development certificate before starting Node.

With [Ollama](https://ollama.com/) running locally, download the model once and run the test from the repository root.

```powershell
ollama pull qwen2.5:0.5b
node tools/dev.mjs --smoke --ollama
```

The launcher creates temporary accounts and credentials. It checks editor search and denied writes, previews a seeded SKU through Ollama, then runs separate simulated purchases with and without owner review. Omit `--ollama` to exercise the deterministic paths independently.

## Preview a product

Start `node tools/dev.mjs`. Follow the [credential setup](MCP.md) in a second terminal. For the seeded release, choose footwear, SKU RIDGE-01 and at least 12,000 cents of available allowance.

```powershell
dotnet run --project src/Dropline.Agent --no-build -- "Please find RIDGE-01" 12000 --ask
```

The numeric argument is the maximum in USD cents. A price in the sentence does not change it. The client shows one matching open release or stops. If extraction fails, check `ollama list` and try a literal SKU without `--ask`. A purchase requires a separate invocation with `--buy`. Combining both modes is invalid.

## Use VS Code

1. Open the repository root after a Debug build. Inspect the [workspace MCP configuration](../.vscode/mcp.json). The command runs the local server DLL over standard input and output.
2. Open the configuration in VS Code and start the dropline server. Supply the demo key and signed mandate from the current demo through the two masked prompts. Keep them out of chat, source files and screenshots.
3. Inspect the seven tools. A compatible MCP client can call `search_products` with query `RIDGE-01` and category `footwear`. The server rejects queue entry, reservation and checkout. The terminal smoke test exercises those same requests without an editor chat subscription.
4. Stop the server and revoke the permission when done. Restart with fresh credentials after replacing the demo database. A masked prompt can still be cached by the editor.

## ADR-032 · Limit model output to a search term

The [adapter](../src/Dropline.Agent/OllamaSearch.cs) posts the user text, extraction instructions and a [structured output schema](https://docs.ollama.com/capabilities/structured-outputs) to loopback port 11434. It never appends the agent credentials, catalog or ledger. Use synthetic text because command history can retain the prompt.

Accept one nonempty query of at most 100 characters copied from the request, ignoring case. Reject extra fields, duplicate keys, control characters and invented text. A valid substring can still be a poor match. The deterministic client filters by scope, remaining budget, explicit price ceiling and sale state. A model error stops the preview.

## ADR-033 · Enforce read-only access in the server

Bind one configured tool instance per process. The server rejects write calls before contacting the API unless launched with the single purchase flag. Credentials still carry the mandate's authority outside this process. Use a trusted host, short-lived permissions and owner review for sensitive actions. The API rechecks the mandate on every delegated step.

See the [architecture and sequence diagrams](DIAGRAMS.md) and [verification record](EVIDENCE.md).

## Sprint 13 · Troubleshooting a rejected preview

A local Qwen preview returned truncated, repetitive JSON on the default backend during release verification. The client stopped before dispatching a purchase. The same prompt passed after starting Ollama with GPU discovery disabled. Backend differences can affect results. Keep the validation checks and use a separate PowerShell window for this optional local fallback.

If you already run Ollama, close your own local instance before starting the temporary server so the loopback port is free. These variables apply to this shell and its children.

```powershell
$env:OLLAMA_HOST = '127.0.0.1:11434'
$env:OLLAMA_NO_CLOUD = '1'
$env:CUDA_VISIBLE_DEVICES = '-1'
$env:ROCR_VISIBLE_DEVICES = '-1'
$env:GGML_VK_VISIBLE_DEVICES = '-1'
$env:OLLAMA_VULKAN = '0'
ollama serve
```

Run the preview smoke command in the project terminal. Stop this temporary server with Ctrl+C and close its window when finished. A successful smoke run checks one request. See the [evaluation](EVALUATION.md) for broader coverage.

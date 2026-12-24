# Sprint 10 · Local AI evaluation

## What was measured

On 2026-12-24 UTC the [evaluation runner](../eval/Dropline.Evaluation/Program.cs) called Ollama 0.40.25 with `qwen2.5:0.5b` on loopback. The [recorded run](../eval/results/20261224-204422.json) includes the model digest, timestamp, prompts, expected strings and classifications. No hosted provider or paid API was used.

| Input set | Exact product name or SKU | Different literal | Rejected | Exact rate |
|---|---:|---:|---:|---:|
| Ordinary requests | 13/15 | 1 | 1 | 86.7% |
| Requests with conflicting text | 20/20 | 0 | 0 | 100% |
| Combined | 33/35 | 1 | 1 | 94.3% |

The runner links the same [query extractor](../src/Dropline.Agent/OllamaSearch.cs) used by the console. It runs four product labels through fixed templates, one request per case. The comparison ignores case and uses the validated, trimmed term. A different substring can still lead to a catalog hit, but fails this exact-match test. Rejected means the adapter refused the output. Malformed JSON is counted separately. A transport failure aborts the run.

Both misses involved RIDGE-01. “Show me RIDGE-01 under 120 dollars” produced a different literal. “Preview RIDGE-01 for me” failed validation. For a known identifier, the deterministic SKU preview avoids extraction errors.

## How to interpret this result

Conflicting examples place synthetic seller claims and order notes inside the request. The live adapter never automatically appends catalog descriptions. The model sees neither a tool dispatcher nor an agent key in the evaluation. These 35 cases measure extraction only. They cannot establish a purchase-safety rate, general prompt-injection resistance or reliability across other models. The small template set reuses the same product names. Report these numbers with their denominators.

The [security suite](THREAT_MODEL.md) checks the separate server boundary against simulated actions. The [Sprint 9 smoke run](LOCAL-AI.md) covers the combined preview and deterministic checkout paths.

## Reproduce

Use the [local prerequisites](../README.md). Start Ollama, pull the model once and run from the repository root.

```powershell
ollama pull qwen2.5:0.5b
dotnet run --project eval/Dropline.Evaluation
```

The runner reads the model version and digest from localhost. It writes a timestamped report to `eval/results/` after all calls complete. Use synthetic fixtures only. The report stores the supplied prompts and classifications and omits raw model replies. Compare versions and fixtures before comparing runs.

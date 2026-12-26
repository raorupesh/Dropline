# Sprint 12 · Local operations and release checks

## Start the stack

Use the [repository prerequisites](../README.md). Build in Debug and install the locked npm dependencies. Ensure Node and the .NET client trust the local HTTPS certificate. The default launcher uses separate, disposable PostgreSQL and Redis processes. No Docker engine, cloud subscription, model or credentials are needed.

| Run from the repository root | Purpose |
|---|---|
| `node tools/dev.mjs` | Start the storefront and worker directly |
| `node tools/dev.mjs --aspire` | Start the same disposable backend with the API and worker managed by Aspire |
| `node tools/dev.mjs --aspire --smoke` | Exercise dashboard reachability, accounts, shopper checkout, approvals and MCP, then shut down |
| `node tools/trace-smoke.mjs` | Collect and check actual trace and metric exports in memory |
| `node load/verify.mjs` | Validate the saved performance evidence offline |

Run one launcher at a time. Reserve HTTPS port 7186 for the storefront. Aspire uses loopback ports 15886 for the dashboard, 15887 for OTLP and 15888 for the resource service. Keep the console sign-in link private. The dashboard can display sensitive resource configuration and logs. Do not forward these ports. Stop interactive runs with Ctrl+C. The temporary database is destroyed on normal shutdown.

The Node launcher provisions the schema before starting the application. It gives AppHost a restricted API connection, a different worker connection and the temporary Redis connection. Running AppHost alone requires those three existing connections as `ConnectionStrings__reservations`, `ConnectionStrings__worker` and `ConnectionStrings__queue`. Do not use the migrator login for either runtime role.

## Inspect a checkout

Use the dashboard link printed by Aspire. Select the API and orders-worker resources. In the trace view look for the checkout route, then the worker operations `payment.settle` and `delivery.consume`. Worker spans reference the original checkout span. They can start after the HTTP response has ended. The metrics are `dropline.request.duration` in milliseconds by route template and status class, and `dropline.worker.processed` by operation. The latter counts processed work, including declined payments or consumed duplicate messages. It is not a revenue or sales counter.

The [trace check](../tools/trace-smoke.mjs) launches the direct stack and a temporary OTLP/HTTP protobuf receiver on loopback. A generated test trace ID groups requests from the synthetic client. Normal independent browser requests need their own upstream trace propagation to share a trace ID. The test requires a queue join, reservation and checkout on the synthetic trace, both worker spans pointing to that checkout, both metric names and no recognized credential markers. It prints a summary and discards payloads. This checks exported data independently of the dashboard UI.

Without `OTEL_EXPORTER_OTLP_ENDPOINT` the demo does not create an export provider. Only loopback HTTP or HTTPS collector endpoints are allowed. An unreachable collector can drop telemetry. Use database evidence for financial reconciliation.

## Continuous integration and delivery

The [workflow](../.github/workflows/verify.yml) runs on pull requests, pushes to main and manual dispatch. It selects a standard Ubuntu runner and skips private repositories to avoid spending private runner minutes. Permissions are read-only and checkout does not retain Git credentials. Actions use pinned revisions. There is no deployment or cloud login.

The job checks Compose and Terraform, restores locked Node packages, builds .NET with warnings as errors, runs domain, unit, integration, inventory race and trace checks, and verifies saved load results. Hosted runners need no Ollama installation. A fresh runner generates a development certificate and adds its public part to the job's local trust bundle.

The release step publishes framework-dependent API and worker directories. A [package check](../tools/check-package.mjs) verifies entry points, runtime manifests and a denylist of private files. Artifact uploads are off by default. Set the repository variable `DROPLINE_UPLOAD_PACKAGE` to `true` to retain the two directories for one day after a successful main push. The bundle requires the matching .NET runtime, migrated database, Redis and separate runtime configuration. No database secrets or migration account should be packaged. This check is not a comprehensive secret scanner. No release tag or live environment is created.

To reproduce packaging, use an empty output directory under the ignored local workspace.

```powershell
dotnet publish src/Dropline.Api -c Release -o .local/package/api
dotnet publish src/Dropline.Worker -c Release -o .local/package/worker
node tools/check-package.mjs .local/package
```

## Optional infrastructure validation

The [Compose definition](../infra/compose.yaml) describes temporary PostgreSQL and Redis services on loopback ports 55432 and 56379. It is a separate dependency configuration. It does not initialize Dropline roles or replace the default launcher. Do not point it at persistent data. Runtime use requires a Linux container engine and temporary random hexadecimal values for `DROPLINE_PG_PASSWORD` and `DROPLINE_REDIS_PASSWORD`. Never save rendered secrets to the repository.

The [Terraform module](../infra/main.tf) reads the Compose topology and derives endpoint outputs. The [plan test](../infra/local.tftest.hcl) checks expected bindings, health checks, temporary storage and privilege settings without a provider, backend or apply operation.

```powershell
docker compose -f infra/compose.yaml config --no-interpolate --quiet
terraform -chdir=infra fmt -check
terraform -chdir=infra init -backend=false -input=false
terraform -chdir=infra validate
terraform -chdir=infra test
```

See the [verification record](EVIDENCE.md) for the distinction between local checks and hosted execution.

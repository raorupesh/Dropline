![Dropline project preview](docs/branding/github-social-preview.png)

# Dropline

A flash-sale storefront built with .NET 10, PostgreSQL and Redis. Join a release, reserve a pair and follow a simulated order through fulfillment. Delegate a purchase to an agent with a spending limit, require owner approval or revoke access. The server enforces these rules even when a local model suggests a product.

![Dropline storefront showing the live Ridge Runner and upcoming Tide Low](docs/assets/storefront.png)

[Run the shopper demo](docs/STOREFRONT.md) · [Review the release candidate](docs/RELEASE.md) · [Explore the architecture](docs/ARCHITECTURE.md)

Everything runs locally with synthetic accounts. Payments and shipping are simulated. No cloud account or model subscription is required.

## Documentation

See the [local k6 measurements](docs/LOADTEST.md) and [recovery drills](docs/RESILIENCE.md). The first 60-second run completed 2,400 catalog reads. Separate transaction tests checked duplicate settlement, queue order, worker recovery and Redis loss.

The [agent security matrix](docs/THREAT_MODEL.md) covers 16 server checks. The latest [local Ollama evaluation](docs/EVALUATION.md) matched 28 of 35 synthetic requests on CPU, down from 33 of 35 previously. Review the product and price before acting on a preview.

Try [local AI previews and the read-only VS Code MCP server](docs/LOCAL-AI.md). After the setup below, run `node tools/dev.mjs --smoke --ollama` with [Ollama running locally](docs/LOCAL-AI.md) and `qwen2.5:0.5b` installed. The standard smoke run needs no model.

Start with the [documentation index](docs/README.md) for business requirements, user stories and the delivery process. The [diagrams](docs/DIAGRAMS.md) follow reservations, checkout and worker delivery. See the [security review](docs/SECURITY.md) for open risks and the [verification record](docs/EVIDENCE.md) for measured results.

## Run locally

After the checks below, verify your local HTTPS certificate with `dotnet dev-certs https --check --trust`, run `node tools/dev.mjs` and visit [the storefront](https://localhost:7186/). Stopping the launcher clears the demo database.

Use the .NET 10 SDK and Node.js with npm. The integration suite and demo also require Redis. On Windows x64, run `./tools/install-redis.ps1` once for the checksum-pinned community build in the ignored `.local` directory. Alternatively, provide `redis-server` on PATH or set `DROPLINE_REDIS_EXECUTABLE` to a local executable. No WSL or service installation is required. From the repository root in PowerShell run

```powershell
npm.cmd ci --prefix tests/ReservationRace
dotnet build Dropline.sln -m:1 -warnaserror
dotnet run --project tests/Dropline.DomainChecks --no-build
dotnet test tests/Dropline.UnitTests --no-build
node tests/ReservationRace/dotnet.mjs
node tests/ReservationRace/run.mjs
```

No cloud credentials, Docker daemon or paid accounts are needed for this path. Both Node commands use disposable databases. Build again after changing C# because the integration launcher runs with `--no-build`.

- **dotnet.mjs** runs the xUnit integration suite against PostgreSQL 18 with restricted database roles and ten migrations and a disposable Redis server. To use Testcontainers instead, configure `ConnectionStrings__queue` for an isolated disposable Redis instance, start a Docker engine with Linux containers and run `dotnet test tests/Dropline.IntegrationTests --no-build` directly. The fixture creates cluster roles. Use only disposable instances and leave the launcher's test environment variables unset.
- **run.mjs** replays the original SQL-only benchmark using migration 001 and a privileged fixture. It runs 20 rounds of 1,000 requests through a pool of 32 connections for 10 units. This measures reservation correctness only.

## Try the flash-sale API

After the Debug build and npm installation above, use an existing ASP.NET Core HTTPS development certificate. Check it with `dotnet dev-certs https --check`. Then run

```powershell
node tools/dev.mjs
```

Open [the local storefront](https://localhost:7186/) after startup. Follow the [shopper walkthrough](docs/STOREFRONT.md) to try the queue and simulated checkout.

Once signed in, open **My agents** to register or revoke a [demo agent](docs/AGENT-IDENTITY.md). Use **Spending permissions and approvals** to issue a signed permission, review pending requests and revoke access. No external agent or paid model is needed.

The launcher starts disposable loopback PostgreSQL and Redis, creates restricted roles, applies migrations, seeds two drops, starts the worker and runs the API at `https://localhost:7186`. Use synthetic data only. Stop with Ctrl+C. Accounts and reservations disappear when the database shuts down. No email is sent. See the [identity contract](docs/IDENTITY.md) for registration, login and password recovery.

Use `node tools/dev.mjs --smoke` for a short HTTPS check when Node trusts the development certificate. The smoke test verifies readiness, token issuance and anonymous denial, registration, login, catalog, worker admission, reservation, cancellation, simulated checkout, fulfillment and agent approval, denial and revocation. See the [API contract](docs/FLASH-SALES.md). Keep certificate validation enabled.

## Health checks

Use `/health/live` and `/health/ready` on the running host. To test missing configuration independently, run `dotnet run --project src/Dropline.Api --no-build --launch-profile http` on loopback port 5186. Expect HTTP 200 for liveness and 503 for readiness. Mapped identity routes reject plaintext HTTP.

Run `node tools/dev.mjs --aspire` to launch the API and worker under Aspire with disposable PostgreSQL and Redis. Run `node tools/trace-smoke.mjs` separately to verify OpenTelemetry export and correlation. See the [operations guide](docs/OPERATIONS.md) for local setup, workflow checks and release packaging.

## Project guide

[Business requirements](ENGINEERING.md#business-requirements) · [Architecture](ENGINEERING.md#architecture) · [SDLC](ENGINEERING.md#software-development-lifecycle) · [Future enhancements](ENGINEERING.md#future-enhancements)

The [MIT license](LICENSE) covers original contributions by Rupeshwar Rao. Other contributors retain their rights. Third-party code, course materials, datasets, media and dependencies remain subject to their respective terms.

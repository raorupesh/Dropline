# Dropline

Dropline is a flash-sale checkout project for shoppers and delegated buying agents. The local HTTPS API supports customer accounts, revocable sessions and owner-only reservation reads. Shoppers can browse drops, join a waiting room, follow live updates, reserve one unit and cancel a hold. See [Sprint 3 workflows](docs/FLASH-DIAGRAMS.md). [Checkout and fulfillment](docs/CHECKOUT.md) use simulated payment decisions and a local PostgreSQL delivery queue. Agents can make [delegated demo purchases](docs/MANDATES.md) within owner-approved spending limits. A [local MCP client](docs/MCP.md) exercises the same queue and spending rules. External payments and Kafka remain future work.

## Documentation

See the [local k6 measurements](docs/LOADTEST.md) and [recovery drills](docs/RESILIENCE.md). The first 60-second run completed 2,400 catalog reads. Separate transaction tests checked duplicate settlement, queue order, worker recovery and Redis loss.

The [agent security matrix](docs/THREAT_MODEL.md) covers 16 server checks. The [local Ollama evaluation](docs/EVALUATION.md) reports 33 exact product matches in 35 synthetic requests, including two ordinary search misses. These are separate measurements.

Try [local AI previews and the read-only VS Code MCP server](docs/LOCAL-AI.md). After the setup below, run `node tools/dev.mjs --smoke --ollama` with Ollama running and `qwen2.5:0.5b` installed. The standard smoke run needs no model.

Start with the [documentation index](docs/README.md) for business requirements, user stories and the delivery process. The [diagrams](docs/DIAGRAMS.md) distinguish the current reservation engine from the proposed checkout service. See the [security review](docs/SECURITY.md) for open risks and the [verification record](docs/EVIDENCE.md) for measured results.

## Run locally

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

- **dotnet.mjs** runs the xUnit integration suite against PostgreSQL 18 with restricted database roles and nine migrations and a disposable Redis server. To use Testcontainers instead, configure `ConnectionStrings__queue` for an isolated disposable Redis instance, start a Docker engine with Linux containers and run `dotnet test tests/Dropline.IntegrationTests --no-build` directly. The fixture creates cluster roles. Use only disposable instances and leave the launcher's test environment variables unset.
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

The optional Aspire AppHost expects an existing, migrated database via `ConnectionStrings__reservations` using only the restricted API login. It starts the API and monitors readiness. It does not provision the database, Redis or worker. Use the Node launcher for the complete flow. Keep the value outside Git and never use the migration login for the API. See [database setup](docs/ARCHITECTURE.md) for prerequisites.

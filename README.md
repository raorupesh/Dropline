# Dropline

Dropline is a flash-sale checkout project for shoppers and delegated buying agents. Sprint 1 connects .NET reservation and expiry use cases to PostgreSQL. The HTTP host exposes health checks only. Authentication, admission, payment and agent checkout are future work.

## Documentation

Start with the [documentation index](docs/README.md) for business requirements, user stories and the delivery process. The [diagrams](docs/DIAGRAMS.md) distinguish the current reservation engine from the proposed checkout service. See the [security review](docs/SECURITY.md) for open risks and the [verification record](docs/EVIDENCE.md) for measured results.

## Run locally

Use the .NET 10 SDK and Node.js with npm. From the repository root in PowerShell run

```powershell
npm.cmd ci --prefix tests/ReservationRace
dotnet build Dropline.sln -m:1 -warnaserror
dotnet run --project tests/Dropline.DomainChecks --no-build
dotnet test tests/Dropline.UnitTests --no-build
node tests/ReservationRace/dotnet.mjs
node tests/ReservationRace/run.mjs
```

No cloud credentials, Docker daemon or paid accounts are needed for this path. Both Node commands use disposable databases. Build again after changing C# because the integration launcher runs with `--no-build`.

- **dotnet.mjs** runs the xUnit integration suite against PostgreSQL 18 with restricted database roles and both EF Core migrations. To use Testcontainers instead, start a Docker engine with Linux containers and run `dotnet test tests/Dropline.IntegrationTests --no-build` directly. The fixture creates cluster roles. Use only disposable instances and leave the launcher's test environment variables unset.
- **run.mjs** replays the original SQL-only benchmark using migration 001 and a privileged fixture. It runs 20 rounds of 1,000 requests through a pool of 32 connections for 10 units. This measures reservation correctness only.

## Health checks

Run `dotnet run --project src/Dropline.Api --no-build` and open [liveness](http://127.0.0.1:5186/health/live) or [readiness](http://127.0.0.1:5186/health/ready). Expect HTTP 200 for liveness and 503 for readiness without a configured database. These are loopback endpoints on the development machine.

The optional Aspire AppHost expects an existing, migrated database via `ConnectionStrings__reservations` using only the restricted API login. It starts the API and monitors readiness. It does not provision a database. Keep the value outside Git and never use the migration login for the API. See [database setup](docs/ARCHITECTURE.md) for prerequisites.

# Dropline

Dropline is a flash-sale checkout project for shoppers and delegated buying agents. The local HTTPS API supports customer accounts, revocable sessions and owner-only reservation reads. Reserve and expiry operations are internal. Queue admission, payment and agent checkout are future work.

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

## Try the identity API

After the Debug build and npm installation above, use an existing ASP.NET Core HTTPS development certificate. Check it with `dotnet dev-certs https --check`. Then run

```powershell
node tools/dev.mjs
```

The launcher starts disposable loopback PostgreSQL, creates restricted roles, applies migrations, then runs the API at `https://localhost:7186`. Use synthetic data only. Stop with Ctrl+C. Accounts and reservations disappear when the database shuts down. No email is sent. See the [identity contract](docs/IDENTITY.md) for registration, login and password recovery.

Use `node tools/dev.mjs --smoke` for a short HTTPS check when Node trusts the development certificate. The smoke test verifies readiness, token issuance and anonymous denial. Keep certificate validation enabled.

## Health checks

Use `/health/live` and `/health/ready` on the running host. To test missing configuration independently, run `dotnet run --project src/Dropline.Api --no-build --launch-profile http` on loopback port 5186. Expect HTTP 200 for liveness and 503 for readiness. Mapped identity routes reject plaintext HTTP.

The optional Aspire AppHost expects an existing, migrated database via `ConnectionStrings__reservations` using only the restricted API login. It starts the API and monitors readiness. It does not provision a database. Keep the value outside Git and never use the migration login for the API. See [database setup](docs/ARCHITECTURE.md) for prerequisites.

# Dropline

Local development currently covers reservation rules and PostgreSQL integration checks. See the [architecture decisions](docs/ARCHITECTURE.md) for the planned checkout system.

## Run locally

Use the .NET 10 SDK and Node.js with npm. From the project root run

```powershell
dotnet build Dropline.sln
dotnet run --project tests/Dropline.DomainChecks
npm.cmd ci --prefix tests/ReservationRace
node tests/ReservationRace/run.mjs
```

No cloud credentials, Docker daemon or paid accounts are needed.

The Node test launches an isolated, temporary PostgreSQL 18 instance, applies the SQL migration and runs 20 rounds. Each checks duplicate reservations and competing expiry workers before submitting 1,000 requests through a pool of 32 connections for 10 units. It measures reservation correctness only. Checkout, payment and HTTP throughput are separate milestones.
